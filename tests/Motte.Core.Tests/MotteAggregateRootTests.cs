using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Extensions.DependencyInjection;
using QuickSql;
using QuickSql.Metadata;
using QuickSql.Schema;
using Motte.Data;
using Motte.Domain.Entities;
using Motte.Domain.Entities.Auditing;
using Motte.Domain.Values;
using Motte.EventBus;
using Motte.EventBus.QuickSql;
using Motte.Id;
using Motte.Modularity;
using Motte.QuickSql;
using Motte.Uow;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Proves the DDD aggregate-root building blocks against a live database: inherited entity keys work with
/// QuickSql, aggregate events reach the event bus through the unit of work, and concurrency stamps rotate
/// on update.
/// </summary>
public sealed class MotteAggregateRootTests : IDisposable
{
    readonly string _database = Path.Combine(Path.GetTempPath(), $"motte-aggregate-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_database))
        {
            File.Delete(_database);
        }
    }

    [Fact]
    public async Task AggregateBaseClassCarriesAnApplicationAssignedKeyAndAuditColumns()
    {
        using var provider = await BuildProviderAsync();
        using (var scope = provider.CreateScope())
        {
            var orm = scope.ServiceProvider.GetRequiredService<QuickSqlOrm>();
            var contract = orm.Schemas.Contract<AggregateDoc>();
            var idColumn = contract.Columns.Single(static column => column.MemberName == nameof(Entity<long>.Id));
            Assert.True(idColumn.IsPrimary);
            Assert.False(idColumn.IsIdentity);
            Assert.Contains(contract.Columns, static column => column.MemberName == "ConcurrencyStamp");

            var context = scope.ServiceProvider.GetRequiredService<AggregateDbContext>();
            var doc = new AggregateDoc { Id = 101, Title = "initial" };
            context.Docs.Add(doc);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);

            Assert.NotEqual(default, doc.CreationTime);
            Assert.False(string.IsNullOrEmpty(doc.ConcurrencyStamp));
        }

        using var witness = provider.CreateScope();
        var stored = (await witness.ServiceProvider.GetRequiredService<AggregateDbContext>()
            .Docs.Where(static doc => doc.Id == 101)
            .ToListAsync(TestContext.Current.CancellationToken)).Single();
        Assert.Equal("initial", stored.Title);
    }

    [Fact]
    public async Task AggregateEventsRunInsideTheUnitOfWorkAndRollbackSuppressesThem()
    {
        using var provider = await BuildProviderAsync();
        var journal = provider.GetRequiredService<Journal>();
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<AggregateDbContext>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
            {
                unitOfWork.Enlist(context);
                var doc = new AggregateDoc { Id = 201, Title = "new" };
                doc.Raise(new AggregateChangedEvent("new", 1));
                doc.Raise(new AggregateChangedEvent("new", 2));
                context.Docs.Add(doc);
                await unitOfWork.CommitAsync(token);
            }
        }

        Assert.Equal(["local:new:1", "local:new:2"], journal.Entries);
        using (var witness = provider.CreateScope())
        {
            var context = witness.ServiceProvider.GetRequiredService<AggregateDbContext>();
            Assert.Single(await context.Docs.Where(static doc => doc.Id == 201).ToListAsync(token));
            Assert.Equal(2, await context.Logs.Where(static log => log.Text.StartsWith("handled:new")).CountAsync(token));
        }

        journal.Clear();
        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<AggregateDbContext>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
            {
                unitOfWork.Enlist(context);
                var doc = new AggregateDoc { Id = 202, Title = "doomed" };
                doc.Raise(new AggregateChangedEvent("doomed", 1));
                context.Docs.Add(doc);
                await unitOfWork.RollbackAsync(token);
            }
        }

        Assert.Empty(journal.Entries);
        using var check = provider.CreateScope();
        Assert.Empty(await check.ServiceProvider.GetRequiredService<AggregateDbContext>()
            .Docs.Where(static doc => doc.Id == 202).ToListAsync(token));
    }

    [Fact]
    public async Task DistributedAggregateEventJoinsTheOutboxTransaction()
    {
        using var provider = await BuildProviderAsync();
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<AggregateDbContext>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
            {
                unitOfWork.Enlist(context);
                var kept = new AggregateDoc { Id = 301, Title = "kept" };
                kept.RaiseIntegration(new AggregateIntegrateEvent("kept"));
                context.Docs.Add(kept);
                await unitOfWork.CommitAsync(token);
            }
        }

        using (var witness = provider.CreateScope())
        {
            var orm = witness.ServiceProvider.GetRequiredService<QuickSqlOrm>();
            var outbox = await orm.Select<MotteEventOutboxRecord>().ToListAsync(token);
            var row = Assert.Single(outbox);
            Assert.Contains("kept", row.Payload, StringComparison.Ordinal);
        }

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<AggregateDbContext>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
            {
                unitOfWork.Enlist(context);
                var rolledBack = new AggregateDoc { Id = 302, Title = "rolled-back" };
                rolledBack.RaiseIntegration(new AggregateIntegrateEvent("rolled-back"));
                context.Docs.Add(rolledBack);
                await unitOfWork.RollbackAsync(token);
            }
        }

        using var check = provider.CreateScope();
        Assert.Single(await check.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<MotteEventOutboxRecord>().ToListAsync(token));
    }

    [Fact]
    public async Task ModifiedAggregateRotatesConcurrencyStampAndRejectsStaleWrites()
    {
        using var provider = await BuildProviderAsync();
        var token = TestContext.Current.CancellationToken;

        using (var seed = provider.CreateScope())
        {
            var context = seed.ServiceProvider.GetRequiredService<AggregateDbContext>();
            context.Docs.Add(new AggregateDoc { Id = 401, Title = "v1" });
            await context.SaveChangesAsync(token);
        }

        using var left = provider.CreateScope();
        using var right = provider.CreateScope();
        var leftContext = left.ServiceProvider.GetRequiredService<AggregateDbContext>();
        var rightContext = right.ServiceProvider.GetRequiredService<AggregateDbContext>();
        var leftDoc = (await leftContext.Docs.Where(static doc => doc.Id == 401).ToListAsync(token)).Single();
        var rightDoc = (await rightContext.Docs.Where(static doc => doc.Id == 401).ToListAsync(token)).Single();
        var originalStamp = leftDoc.ConcurrencyStamp;

        leftDoc.Title = "v2";
        await leftContext.SaveChangesAsync(token);
        Assert.NotEqual(originalStamp, leftDoc.ConcurrencyStamp);

        rightDoc.Title = "v3";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => rightContext.SaveChangesAsync(token));
    }

    [Fact]
    public async Task EventsRaisedByAPreCommitHandlerAreStillDeliveredBeforeCommit()
    {
        using var provider = await BuildProviderAsync();
        var journal = provider.GetRequiredService<Journal>();
        var token = TestContext.Current.CancellationToken;

        using var scope = provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
        var context = scope.ServiceProvider.GetRequiredService<AggregateDbContext>();
        await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
        {
            unitOfWork.Enlist(context);
            context.Docs.Add(new AggregateDoc { Id = 501, Title = "target" });
            var source = new AggregateDoc { Id = 502, Title = "source" };
            source.Raise(new AggregateChangedEvent("chain", 0));
            context.Docs.Add(source);
            await unitOfWork.CommitAsync(token);
        }

        Assert.Contains("local:chain:0", journal.Entries);
        Assert.Contains("nested", journal.Entries);
        using var witness = provider.CreateScope();
        var target = (await witness.ServiceProvider.GetRequiredService<AggregateDbContext>()
            .Docs.Where(static doc => doc.Id == 501).ToListAsync(token)).Single();
        Assert.Equal("changed-by-handler", target.Title);
    }

    [Fact]
    public void ValueObjectComparesAtomicAndNestedValues()
    {
        var first = new TestMoney(12.50m, "CNY");
        var same = new TestMoney(12.50m, "CNY");
        var differentAmount = new TestMoney(12.51m, "CNY");
        var differentCurrency = new TestMoney(12.50m, "USD");

        Assert.True(first.ValueEquals(same));
        Assert.False(first.ValueEquals(differentAmount));
        Assert.False(first.ValueEquals(differentCurrency));
        Assert.False(first.ValueEquals(null));
        Assert.False(first.ValueEquals(new TestAddress("road")));
        Assert.True(new TestMoney(12.50m, null).ValueEquals(new TestMoney(12.50m, null)));
        Assert.False(new TestMoney(12.50m, null).ValueEquals(new TestMoney(12.50m, "CNY")));
    }

    [Fact]
    public void EntityHelperComparesKeyedEntitiesAndHandlesKeyGenerationOptOut()
    {
        var first = new AggregateDoc { Id = 701, Title = "a" };
        var sameKey = new AggregateDoc { Id = 701, Title = "b" };
        var otherKey = new AggregateDoc { Id = 702, Title = "a" };
        var transient = new AggregateDoc { Title = "c" };

        Assert.True(first.EntityEquals(sameKey));
        Assert.False(first.EntityEquals(otherKey));
        Assert.False(first.EntityEquals(transient));
        Assert.True(first.EntityEquals(first));
        Assert.True(EntityHelper.HasDefaultId(transient));
        Assert.False(EntityHelper.HasDefaultId(first));
        Assert.Equal(typeof(long), EntityHelper.FindPrimaryKeyType<AggregateDoc>());
        Assert.True(EntityHelper.IsMultiTenant<AggregateDoc>());

        var tenantScoped = new TenantProbe { Id = 701, TenantId = 1 };
        var otherTenant = new TenantProbe { Id = 701, TenantId = 2 };
        Assert.False(tenantScoped.EntityEquals(otherTenant));

        var fixedEntity = new FixedEntity();
        EntityHelper.TrySetId(fixedEntity, () => 999, checkForDisableIdGenerationAttribute: true);
        Assert.Equal(42, fixedEntity.Id);
        EntityHelper.TrySetId(fixedEntity, () => 999);
        Assert.Equal(999, fixedEntity.Id);
    }

    async Task<ServiceProvider> BuildProviderAsync()
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton<Journal>();
        services.AddScoped<AggregateDbContext>();
        services.AddMotteApplication<AggregateHostModule>();
        services.Configure<MotteQuickSqlOptions>(static options => options.ApplyTenantFilters = false);
        services.AddSingleton<IQuickSqlSchemaContributor, AggregateSchemaContributor>();
        services.AddMotteDomainEventHandler<AggregateChangedEvent, AggregateChangedHandler>();
        services.AddMotteDomainEventHandler<AggregateNestedEvent, AggregateNestedHandler>();
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_database}", static builder =>
        {
            builder.SchemaSync = SchemaSyncPolicy.Execute;
            builder.ForceSchemaSync = true;
        });

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await MotteQuickSqlSchema.SyncStructureAsync(provider);
        return provider;
    }

    sealed class Journal
    {
        readonly List<string> _entries = [];

        public IReadOnlyList<string> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public void Add(string entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }

        public void Clear()
        {
            lock (_entries)
            {
                _entries.Clear();
            }
        }
    }

    sealed record AggregateChangedEvent(string Title, int Sequence) : IMotteDomainEvent;

    sealed record AggregateNestedEvent(string Title) : IMotteDomainEvent;

    sealed record AggregateIntegrateEvent(string Title) : IMotteIntegrationEvent;

    sealed class AggregateChangedHandler(Journal journal, AggregateDbContext db, IMotteIdGenerator ids)
        : IMotteDomainEventHandler<AggregateChangedEvent>
    {
        public async ValueTask HandleAsync(AggregateChangedEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add($"local:{eventData.Title}:{eventData.Sequence}");
            if (string.Equals(eventData.Title, "chain", StringComparison.Ordinal))
            {
                var target = (await db.Docs
                    .Where(static doc => doc.Title == "target")
                    .ToListAsync(cancellationToken)).Single();
                target.Title = "changed-by-handler";
                target.Raise(new AggregateNestedEvent("nested"));
            }

            // Deliberately not saved here: the unit of work's post-callback save must persist it.
            db.Logs.Add(new AggregateLog
            {
                Id = ids.NextId(),
                Text = $"handled:{eventData.Title}:{eventData.Sequence}",
            });
        }
    }

    sealed class AggregateNestedHandler(Journal journal) : IMotteDomainEventHandler<AggregateNestedEvent>
    {
        public ValueTask HandleAsync(AggregateNestedEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add(eventData.Title);
            return ValueTask.CompletedTask;
        }
    }

    sealed class AggregateSchemaContributor : IQuickSqlSchemaContributor
    {
        public void RegisterEntities(QuickSqlOrm orm)
        {
            orm.Schemas.Contract<AggregateDoc>();
            orm.Schemas.Contract<AggregateLog>();
        }
    }

    sealed class TestMoney(decimal amount, string? currency) : ValueObject
    {
        public decimal Amount { get; } = amount;

        public string? Currency { get; } = currency;

        protected override IEnumerable<object?> GetAtomicValues()
        {
            yield return Amount;
            yield return Currency;
        }
    }

    sealed class TestAddress(string street) : ValueObject
    {
        public string Street { get; } = street;

        protected override IEnumerable<object?> GetAtomicValues()
        {
            yield return Street;
        }
    }
}

[Table("AggregateDoc")]
sealed class AggregateDoc : FullAuditedAggregateRoot<long>, ITenantEntity
{
    public long? TenantId { get; set; }

    public string Title { get; set; } = string.Empty;

    public void Raise(IMotteDomainEvent eventData) => AddLocalEvent(eventData);

    public void RaiseIntegration(IMotteIntegrationEvent eventData) => AddDistributedEvent(eventData);
}

[Table("AggregateLog")]
sealed class AggregateLog : Entity<long>
{
    public string Text { get; set; } = string.Empty;
}

sealed class TenantProbe : Entity<long>, ITenantEntity
{
    public long? TenantId { get; set; }
}

sealed class FixedEntity : Entity<long>
{
    [DisableIdGeneration]
    public override long Id { get; set; } = 42;
}

sealed class AggregateDbContext(QuickSqlOrm orm, IServiceProvider services) : MotteDbContext(orm, services)
{
    public DbSet<AggregateDoc> Docs => Set<AggregateDoc>();

    public DbSet<AggregateLog> Logs => Set<AggregateLog>();
}

[DependsOn(typeof(MotteQuickSqlModule), typeof(MotteEventBusQuickSqlModule))]
sealed class AggregateHostModule : MotteModule;
