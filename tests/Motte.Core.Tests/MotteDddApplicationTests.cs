using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuickSql;
using QuickSql.Query;
using QuickSql.Schema;
using Motte.Application;
using Motte.Application.Dtos;
using Motte.Application.Services;
using Motte.Authorization;
using Motte.Data;
using Motte.DependencyInjection;
using Motte.Domain.Repositories;
using Motte.Domain.Entities.Events.Distributed;
using Motte.Domain.Entities.Auditing;
using Motte.Domain.Services;
using Motte.EventBus;
using Motte.Id;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.ObjectMapping;
using Motte.ObjectMapping.DependencyInjection;
using Motte.QuickSql;
using Motte.Security;
using Motte.Uow;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Proves the shared DDD contracts, DTO bases, paging helpers, and CRUD application services against a live
/// QuickSql database using Motte's compile-time object mapping registrations.
/// </summary>
public sealed class MotteDddApplicationTests : IDisposable
{
    readonly string _database = Path.Combine(Path.GetTempPath(), $"motte-ddd-app-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_database))
        {
            File.Delete(_database);
        }
    }

    [Fact]
    public void DistributedEtoCarriesTenantAndRoundTripsJson()
    {
        var eto = new TestEntityEto { Id = 42, TenantId = 7, Name = "item" };
        var created = new EntityCreatedEto<TestEntityEto>(eto);

        Assert.True(created.IsMultiTenant(out long? tenantId));
        Assert.Equal(7, tenantId);
        Assert.IsAssignableFrom<IMotteIntegrationEvent>(created);

        var json = MotteEventJson.SerializePayload(created, typeof(EntityCreatedEto<TestEntityEto>));
        var restored = Assert.IsType<EntityCreatedEto<TestEntityEto>>(
            MotteEventJson.DeserializePayload(json, typeof(EntityCreatedEto<TestEntityEto>)));
        Assert.Equal(42, restored.Entity.Id);
        Assert.Equal("item", restored.Entity.Name);

        var eventName = MotteIntegrationEventName.For<EntityCreatedEto<TestEntityEto>>();
        Assert.Equal(
            "Motte.Domain.Entities.Events.Distributed.EntityCreatedEto`1[Motte.Core.Tests.TestEntityEto]",
            eventName);
        Assert.DoesNotContain("Version=", eventName, StringComparison.Ordinal);

        var hostEvent = new EntityUpdatedEto<EntityEto>(new EntityEto("Demo.Item", "1"));
        Assert.False(hostEvent.IsMultiTenant(out long? hostTenant));
        Assert.Null(hostTenant);

        var options = new MotteDistributedEntityEventOptions();
        options.AutoEventSelectors.Add(new NamedTypeSelector("tenant", static type => typeof(ITenantEntity).IsAssignableFrom(type)));
        options.EtoMappings.Add<TestEntityEto, TestEntityEto>();
        Assert.Single(options.AutoEventSelectors);
        Assert.Equal(typeof(TestEntityEto), options.EtoMappings[typeof(TestEntityEto)].EtoType);
    }

    [Fact]
    public void AuditDtosAndPagingInputsMatchMotteConventions()
    {
        var dto = new TestItemDto
        {
            Id = 5,
            Title = "first",
            CreationTime = new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc),
            CreatorId = "u1",
        };

        Assert.IsAssignableFrom<ICreationAudited>(dto);
        Assert.IsAssignableFrom<IModificationAudited>(dto);
        Assert.IsAssignableFrom<IFullAudited>(dto);
        Assert.Equal(5, dto.Id);
        Assert.Equal("u1", dto.CreatorId);

        var input = new PagedIndexInput();
        Assert.Equal(1, input.PageIndex);
        Assert.Equal(PagedSizeRequestInput.DefaultPageSize, input.PageSize);

        var tooLarge = new PagedSizeRequestInput { PageSize = PagedSizeRequestInput.MaxPageSizeCount + 1 };
        var result = Assert.Single(tooLarge.Validate(new ValidationContext(tooLarge)));
        Assert.Contains(nameof(PagedSizeRequestInput.PageSize), result.MemberNames);

        Assert.Empty(new PagedSizeRequestInput { PageSize = 10 }.Validate(new ValidationContext(tooLarge)));
        Assert.Empty(new ListResultDto<int>().Items);
        Assert.Equal(3, PagedResultDto<int>.Create(3, [1, 2]).Total);
        Assert.Equal("footer", PagedAndFooterResultDto<int, string>.Create(1, [1], "footer").Footer);
    }

    [Fact]
    public async Task CrudAppServiceCreatesReadsPagesUpdatesAndDeletes()
    {
        using var provider = await BuildProviderAsync();
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<TestItemAppService>();

        var firstId = await service.CreateAsync(new ItemCreateInput { Title = "beta" });
        var secondId = await service.CreateAsync(new ItemCreateInput { Title = "alpha" });
        var thirdId = await service.CreateAsync(new ItemCreateInput { Title = "gamma" });
        Assert.True(firstId > 0);
        Assert.NotEqual(firstId, secondId);
        Assert.NotEqual(secondId, thirdId);

        var detail = await service.GetAsync(secondId);
        Assert.Equal("alpha", detail.Title);
        Assert.NotEqual(default, detail.CreationTime);
        Assert.Equal("u1", detail.CreatorId);
        using (var stored = provider.CreateScope())
        {
            var row = (await stored.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Items.Where(item => item.Id == secondId)
                .ToListAsync(TestContext.Current.CancellationToken)).Single();
            Assert.Equal("tester", row.CreatorName);
        }

        var page = await service.GetAsync(new PagedAndSortedRequestInput
        {
            PageIndex = 2,
            PageSize = 2,
            Sorting = "Title asc",
        });
        Assert.Equal(3, page.Total);
        Assert.Equal(["gamma"], page.Items.Select(static item => item.Title));

        var update = new ItemUpdateInput { Id = 999, Title = "alpha-updated", Note = "changed" };
        await service.UpdateAsync(secondId, update);
        Assert.Equal(secondId, update.Id);

        var updated = await service.GetAsync(secondId);
        Assert.Equal("alpha-updated", updated.Title);
        Assert.Equal("changed", updated.Note);
        Assert.NotNull(updated.ModificationTime);
        using (var stored = provider.CreateScope())
        {
            var row = (await stored.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Items.Where(item => item.Id == secondId)
                .ToListAsync(TestContext.Current.CancellationToken)).Single();
            Assert.Equal("tester", row.ModifierName);
        }

        await service.DeleteAsync(firstId);
        var deletedNames = await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Ado.QueryAsync<string>($"SELECT DeleterName AS Value FROM DddTestItem WHERE Id = {firstId}");
        Assert.Equal("tester", deletedNames.Single());
        var remaining = await service.GetAsync(new PagedAndSortedRequestInput
        {
            PageIndex = 1,
            PageSize = 10,
            Sorting = "Title asc",
        });
        Assert.Equal(2, remaining.Total);
        Assert.Equal(["alpha-updated", "gamma"], remaining.Items.Select(static item => item.Title));
    }

    [Fact]
    public async Task ApplicationServicePolicyCheckUsesPermissionChecker()
    {
        using var provider = await BuildProviderAsync();
        using var scope = provider.CreateScope();
        var probe = scope.ServiceProvider.GetRequiredService<PolicyProbeService>();

        await probe.CheckAsync(null);
        await probe.CheckAsync("Items.Read");

        var exception = await Assert.ThrowsAsync<MotteForbiddenException>(
            () => probe.CheckAsync("Items.Delete"));
        Assert.Equal("Authz.PermissionDenied", exception.Code);
        Assert.Equal("Items.Delete", exception.PermissionName);
    }

    [Fact]
    public async Task CrudAppServiceAdaptsAKeyedOnlyRepository()
    {
        using var provider = await BuildProviderAsync();
        using var scope = provider.CreateScope();
        var inner = new MotteRepository<ApplicationDbContext, TestItem, long>(
            scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
            scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>());
        var service = new TestItemAppService(new KeyedOnlyItemRepository(inner))
        {
            LazyServiceProvider = scope.ServiceProvider.GetRequiredService<IMotteLazyServiceProvider>(),
        };

        var id = await service.CreateAsync(new ItemCreateInput { Title = "adapter" });
        var detail = await service.GetAsync(id);
        var page = await service.GetAsync(new PagedAndSortedRequestInput
        {
            PageIndex = 1,
            PageSize = 10,
            Sorting = "Title asc",
        });

        Assert.Equal("adapter", detail.Title);
        Assert.Equal(1, page.Total);
        Assert.Equal(id, page.Items.Single().Id);
    }

    [Fact]
    public async Task EntityConstructorCapturesTheAmbientTenant()
    {
        using var provider = await BuildProviderAsync();
        using var scope = provider.CreateScope();
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(new TenantInfo(42, "t", "Tenant")))
        {
            Assert.Equal(42, CurrentTenantAccessor.CurrentId);
            Assert.Equal(42, new TestItem { Id = 1, Title = "scoped" }.TenantId);
            Assert.Equal(9, new FixedTenantItem().TenantId);
        }

        Assert.Null(CurrentTenantAccessor.CurrentId);
        Assert.Null(new TestItem { Id = 2, Title = "host" }.TenantId);
        Assert.Equal(9, new FixedTenantItem().TenantId);
    }

    [Fact]
    public async Task DomainServiceExposesScopeConveniences()
    {
        using var provider = await BuildProviderAsync();
        using var scope = provider.CreateScope();
        var probe = new DomainServiceProbe
        {
            LazyServiceProvider = scope.ServiceProvider.GetRequiredService<IMotteLazyServiceProvider>(),
        };

        Assert.IsAssignableFrom<IDomainService>(probe);
        Assert.Same(scope.ServiceProvider.GetRequiredService<ICurrentTenant>(), probe.CurrentTenantValue);
        Assert.Same(scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>(), probe.UowManagerValue);
        Assert.Null(probe.CurrentUowValue);
        Assert.NotNull(probe.IdGeneratorValue);
        Assert.Same(scope.ServiceProvider.GetRequiredService<TimeProvider>(), probe.ClockValue);
        Assert.NotNull(probe.LoggerValue);
    }

    [Fact]
    public async Task ListQueryRejectsOutOfRangePaging()
    {
        using var provider = await BuildProviderAsync();
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<TestItemAppService>();
        await service.CreateAsync(new ItemCreateInput { Title = "page-guard" });

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.GetAsync(new PagedAndSortedRequestInput { PageIndex = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.GetAsync(new PagedAndSortedRequestInput { PageIndex = int.MaxValue, PageSize = 1000 }));
    }

    async Task<ServiceProvider> BuildProviderAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        var currentUser = new TestCurrentUser("u1", "tester");
        services.AddSingleton<ICurrentUser>(currentUser);
        services.AddLogging();
        var checker = new FakePermissionChecker("Items.Read");
        services.AddSingleton(checker);
        services.AddSingleton<IMottePermissionChecker>(checker);
        services.AddScoped<ApplicationDbContext>();
        services.AddScoped<IRepository<TestItem, long>>(static sp => new MotteRepository<ApplicationDbContext, TestItem, long>(
            sp.GetRequiredService<ApplicationDbContext>(),
            sp.GetRequiredService<IMotteUnitOfWorkManager>()));
        services.AddScoped<TestItemAppService>();
        services.AddScoped<PolicyProbeService>();
        services.AddMotteApplication<ApplicationHostModule>();
        services.Configure<MotteQuickSqlOptions>(static options => options.ApplyTenantFilters = false);
        services.AddSingleton<IQuickSqlSchemaContributor>(new ApplicationSchemaContributor());
        services.AddMotteObjectMapper<ItemCreateInput, TestItem, ItemCreateMapper>();
        services.AddMotteObjectUpdater<ItemUpdateInput, TestItem, ItemUpdateUpdater>();
        services.AddMotteObjectMapper<TestItem, TestItemDto, ItemDtoMapper>();
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_database}", static builder =>
        {
            builder.SchemaSync = SchemaSyncPolicy.Execute;
            builder.ForceSchemaSync = true;
        });

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await MotteQuickSqlSchema.SyncStructureAsync(provider);
        return provider;
    }
}

[Table("DddTestItem")]
public sealed class TestItem : FullAuditedAggregateRootWithUserNames<long>, ITenantEntity
{
    public long? TenantId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Note { get; set; }
}

sealed class FixedTenantItem : Motte.Domain.Entities.Entity<long>, ITenantEntity
{
    public long? TenantId { get; set; } = 9;
}

sealed class ApplicationDbContext(QuickSqlOrm orm, IServiceProvider services) : MotteDbContext(orm, services)
{
    public DbSet<TestItem> Items => Set<TestItem>();
}

sealed class ApplicationSchemaContributor : IQuickSqlSchemaContributor
{
    public void RegisterEntities(QuickSqlOrm orm) => orm.Schemas.Contract<TestItem>();
}

public sealed class TestEntityEto : EntityEto<long>, ITenantEntity
{
    public long? TenantId { get; set; }

    public string Name { get; set; } = string.Empty;
}

public sealed class TestItemDto : FullAuditedEntityDto<long>
{
    public string Title { get; set; } = string.Empty;

    public string? Note { get; set; }
}

public sealed class ItemCreateInput
{
    public string Title { get; set; } = string.Empty;
}

public sealed class ItemUpdateInput : IEntityDto<long>
{
    public long Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Note { get; set; }
}

public sealed class ItemCreateMapper : IMotteObjectMapper<ItemCreateInput, TestItem>
{
    public TestItem Map(ItemCreateInput source) => new() { Title = source.Title };
}

public sealed class ItemUpdateUpdater : IMotteObjectUpdater<ItemUpdateInput, TestItem>
{
    public void Map(ItemUpdateInput source, TestItem destination)
    {
        destination.Title = source.Title;
        destination.Note = source.Note;
    }
}

public sealed class ItemDtoMapper : IMotteObjectMapper<TestItem, TestItemDto>
{
    public TestItemDto Map(TestItem source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Note = source.Note,
        CreationTime = source.CreationTime,
        CreatorId = source.CreatorId,
        ModificationTime = source.ModificationTime,
        ModifierId = source.ModifierId,
        IsDeleted = source.IsDeleted,
        DeletedAt = source.DeletedAt,
    };
}

public sealed class TestItemAppService(IRepository<TestItem, long> repository)
    : CrudAppService<TestItem, TestItemDto, long, PagedAndSortedRequestInput, ItemCreateInput, ItemUpdateInput>(
        repository);

sealed class DomainServiceProbe : DomainService
{
    public ICurrentTenant CurrentTenantValue => CurrentTenant;

    public IMotteUnitOfWorkManager UowManagerValue => UnitOfWorkManager;

    public IMotteUnitOfWork? CurrentUowValue => CurrentUnitOfWork;

    public IMotteIdGenerator IdGeneratorValue => IdGenerator;

    public TimeProvider ClockValue => Clock;

    public ILogger LoggerValue => Logger;
}

public sealed class PolicyProbeService : ApplicationService
{
    public Task CheckAsync(string? policyName) => CheckPolicyAsync(policyName);
}

sealed class KeyedOnlyItemRepository(IRepository<TestItem, long> inner) : IRepository<TestItem, long>
{
    public ValueTask<TestItem> GetAsync(long key, CancellationToken cancellationToken = default)
        => inner.GetAsync(key, cancellationToken);

    public ValueTask<TestItem?> FindAsync(long key, CancellationToken cancellationToken = default)
        => inner.FindAsync(key, cancellationToken);

    public ValueTask<TestItem> GetAsync(long key, bool tracking, CancellationToken cancellationToken = default)
        => inner.GetAsync(key, tracking, cancellationToken);

    public ValueTask<TestItem?> FindAsync(long key, bool tracking, CancellationToken cancellationToken = default)
        => inner.FindAsync(key, tracking, cancellationToken);

    public ValueTask<IReadOnlyList<TestItem>> GetListAsync(
        System.Linq.Expressions.Expression<Func<TestItem, bool>>? predicate = null,
        string? sorting = null,
        CancellationToken cancellationToken = default)
        => inner.GetListAsync(predicate, sorting, cancellationToken);

    public ValueTask<PagedResult<TestItem>> GetPagedListAsync(
        int skipCount,
        int maxResultCount,
        System.Linq.Expressions.Expression<Func<TestItem, bool>>? predicate = null,
        string? sorting = null,
        CancellationToken cancellationToken = default)
        => inner.GetPagedListAsync(skipCount, maxResultCount, predicate, sorting, cancellationToken);

    public ValueTask<int> CountAsync(
        System.Linq.Expressions.Expression<Func<TestItem, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
        => inner.CountAsync(predicate, cancellationToken);

    public ValueTask<bool> AnyAsync(
        System.Linq.Expressions.Expression<Func<TestItem, bool>>? predicate = null,
        CancellationToken cancellationToken = default)
        => inner.AnyAsync(predicate, cancellationToken);

    public IQuery<TestItem> Query() => inner.Query();

    public ValueTask<TestItem> InsertAsync(TestItem entity, bool autoSave = false, CancellationToken cancellationToken = default)
        => inner.InsertAsync(entity, autoSave, cancellationToken);

    public ValueTask InsertManyAsync(IEnumerable<TestItem> entities, bool autoSave = false, CancellationToken cancellationToken = default)
        => inner.InsertManyAsync(entities, autoSave, cancellationToken);

    public ValueTask<TestItem> UpdateAsync(TestItem entity, bool autoSave = false, CancellationToken cancellationToken = default)
        => inner.UpdateAsync(entity, autoSave, cancellationToken);

    public ValueTask DeleteAsync(long key, bool autoSave = false, CancellationToken cancellationToken = default)
        => inner.DeleteAsync(key, autoSave, cancellationToken);

    public ValueTask DeleteAsync(TestItem entity, bool autoSave = false, CancellationToken cancellationToken = default)
        => inner.DeleteAsync(entity, autoSave, cancellationToken);

    public ValueTask DeleteManyAsync(IEnumerable<long> keys, bool autoSave = false, CancellationToken cancellationToken = default)
        => inner.DeleteManyAsync(keys, autoSave, cancellationToken);
}

public sealed class FakePermissionChecker(params string[] granted) : IMottePermissionChecker
{
    readonly HashSet<string> _granted = new(granted, StringComparer.Ordinal);

    public ValueTask<bool> IsGrantedAsync(string name, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(_granted.Contains(name));

    public ValueTask<IReadOnlyDictionary<string, bool>> IsGrantedAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<string, bool> result = names
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(static name => name, name => _granted.Contains(name), StringComparer.Ordinal);
        return ValueTask.FromResult(result);
    }

    public ValueTask<bool> IsGrantedAnyAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(names.Any(_granted.Contains));
}

[DependsOn(typeof(MotteDddApplicationModule), typeof(MotteQuickSqlModule))]
public sealed class ApplicationHostModule : MotteModule;
