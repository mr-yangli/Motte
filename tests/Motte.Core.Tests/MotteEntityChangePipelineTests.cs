using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Motte.Domain.Entities;
using Motte.Domain.Entities.Auditing;
using Motte.Domain.Entities.Events;
using Motte.Domain.Entities.Events.Distributed;
using Motte.Domain.Repositories;
using Motte.EventBus;
using Motte.EventBus.QuickSql;
using Motte.Modularity;
using Motte.ObjectMapping;
using Motte.ObjectMapping.DependencyInjection;
using Motte.QuickSql;
using Motte.Uow;
using QuickSql;
using QuickSql.Schema;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Proves the entity change pipeline end to end: tracked writes publish local EntityChanged events, UoW
/// defers those events until commit, configured entities map to ETOs and publish integration events, and
/// a derived synchronizer applies created/updated/deleted ETOs through the repository.
/// </summary>
public sealed class MotteEntityChangePipelineTests : IDisposable
{
    readonly string _database = Path.Combine(Path.GetTempPath(), $"motte-entity-events-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_database))
        {
            File.Delete(_database);
        }
    }

    [Fact]
    public async Task TrackedWritesPublishLocalEntityChangeEvents()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, services =>
        {
            services.AddMotteDomainEventHandler<EntityCreatedEventData<PipelineDoc>, CreatedHandler>();
            services.AddMotteDomainEventHandler<EntityUpdatedEventData<PipelineDoc>, UpdatedHandler>();
            services.AddMotteDomainEventHandler<EntityDeletedEventData<PipelineDoc>, DeletedHandler>();
            services.AddMotteDomainEventHandler<EntityChangedEventData<PipelineDoc>, ChangedHandler>();
        });
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();

        var doc = new PipelineDoc { Id = 1001, Title = "v1" };
        context.Docs.Add(doc);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["created:1001:v1", "changed:1001:v1"], journal.Entries);

        doc.Title = "v2";
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(
            ["created:1001:v1", "changed:1001:v1", "updated:1001:v2", "changed:1001:v2"],
            journal.Entries);

        context.Docs.Remove(doc);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(
            ["created:1001:v1", "changed:1001:v1", "updated:1001:v2", "changed:1001:v2", "deleted:1001:v2", "changed:1001:v2"],
            journal.Entries);
        Assert.Empty(transport.Published);
    }

    [Fact]
    public async Task UnitOfWorkDefersEntityChangeEventsUntilCommitAndDropsThemOnRollback()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, services =>
        {
            services.AddMotteDomainEventHandler<EntityCreatedEventData<PipelineDoc>, CreatedHandler>();
            services.AddMotteDomainEventHandler<EntityChangedEventData<PipelineDoc>, ChangedHandler>();
        });
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            unitOfWork.Enlist(context);
            context.Docs.Add(new PipelineDoc { Id = 2001, Title = "rolled" });
            await unitOfWork.SaveChangesAsync(token);
            Assert.Empty(journal.Entries);
            await unitOfWork.RollbackAsync(token);
        }

        Assert.Empty(journal.Entries);

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            unitOfWork.Enlist(context);
            context.Docs.Add(new PipelineDoc { Id = 2002, Title = "committed" });
            await unitOfWork.SaveChangesAsync(token);
            Assert.Empty(journal.Entries);
            await unitOfWork.CommitAsync(token);
        }

        Assert.Equal(["created:2002:committed", "changed:2002:committed"], journal.Entries);
        using var witness = provider.CreateScope();
        Assert.NotNull(await witness.ServiceProvider.GetRequiredService<IRepository<PipelineDoc, long>>()
            .FindAsync(2002, token));
    }

    [Fact]
    public async Task RollbackDiscardsQueuedEventsBeforeALaterSaveInTheSameScope()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, services =>
        {
            services.AddMotteDomainEventHandler<EntityCreatedEventData<PipelineDoc>, CreatedHandler>();
            services.AddMotteDomainEventHandler<EntityChangedEventData<PipelineDoc>, ChangedHandler>();
        });
        var token = TestContext.Current.CancellationToken;

        using var scope = provider.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
        var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();
        await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
        {
            unitOfWork.Enlist(context);
            context.Docs.Add(new PipelineDoc { Id = 2101, Title = "rolled" });
            await unitOfWork.SaveChangesAsync(token);
            await unitOfWork.RollbackAsync(token);
        }

        context.Docs.Add(new PipelineDoc { Id = 2102, Title = "after" });
        await context.SaveChangesAsync(token);
        Assert.Equal(["created:2102:after", "changed:2102:after"], journal.Entries);
    }

    [Fact]
    public async Task ConfiguredEntityMapsToEtoAndPublishesDistributedEvent()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, services =>
        {
            services.AddMotteObjectMapper<PipelineDoc, PipelineDocEto, PipelineDocEtoMapper>();
        }, options =>
        {
            options.AutoEventSelectors.Add<PipelineDoc>();
            options.EtoMappings.Add<PipelineDoc, PipelineDocEto>();
        });
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();

        using (scope.ServiceProvider.GetRequiredService<Motte.MultiTenancy.ICurrentTenant>()
                   .Change(new Motte.MultiTenancy.TenantInfo(7, "t", "Tenant")))
        {
            var doc = new PipelineDoc { Id = 3001, Title = "distributed" };
            context.Docs.Add(doc);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var envelope = Assert.Single(transport.Published);
        Assert.Equal(MotteIntegrationEventName.For<EntityCreatedEto<PipelineDocEto>>(), envelope.EventName);
        var created = Assert.IsType<EntityCreatedEto<PipelineDocEto>>(
            MotteEventJson.DeserializePayload(envelope.Payload, typeof(EntityCreatedEto<PipelineDocEto>)));
        Assert.Equal(3001, created.Entity.Id);
        Assert.Equal("distributed", created.Entity.Title);
        Assert.Equal(7, created.Entity.TenantId);
        Assert.True(created.IsMultiTenant(out var tenantId));
        Assert.Equal(7, tenantId);
    }

    [Fact]
    public async Task DistributedEntityEventJoinsTheOutboxAndRollsBackWithTheTransaction()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, services =>
        {
            services.AddMotteObjectMapper<PipelineDoc, PipelineDocEto, PipelineDocEtoMapper>();
        }, options =>
        {
            options.AutoEventSelectors.Add<PipelineDoc>();
            options.EtoMappings.Add<PipelineDoc, PipelineDocEto>();
        }, useOutbox: true);
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            unitOfWork.Enlist(context);
            context.Docs.Add(new PipelineDoc { Id = 6001, Title = "rolled" });
            await unitOfWork.SaveChangesAsync(token);
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Select<MotteEventOutboxRecord>().CountAsync(token));
            await unitOfWork.RollbackAsync(token);
        }

        using (var scope = provider.CreateScope())
        {
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Select<MotteEventOutboxRecord>().CountAsync(token));
        }

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            unitOfWork.Enlist(context);
            context.Docs.Add(new PipelineDoc { Id = 6002, Title = "committed" });
            await unitOfWork.CommitAsync(token);
        }

        Assert.Empty(transport.Published);
        var sent = await provider.GetRequiredService<MotteEventOutboxRunner>().RunOnceAsync(token);
        Assert.Equal(1, sent);
        var envelope = Assert.Single(transport.Published);
        Assert.Equal(MotteIntegrationEventName.For<EntityCreatedEto<PipelineDocEto>>(), envelope.EventName);
        var created = Assert.IsType<EntityCreatedEto<PipelineDocEto>>(
            MotteEventJson.DeserializePayload(envelope.Payload, typeof(EntityCreatedEto<PipelineDocEto>)));
        Assert.Equal(6002, created.Entity.Id);
        Assert.Equal("committed", created.Entity.Title);
    }

    [Fact]
    public async Task DistributedEventsDeferDirectPublishUntilATransactionalUnitOfWorkCommits()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, services =>
        {
            services.AddMotteObjectMapper<PipelineDoc, PipelineDocEto, PipelineDocEtoMapper>();
        }, options =>
        {
            options.AutoEventSelectors.Add<PipelineDoc>();
            options.EtoMappings.Add<PipelineDoc, PipelineDocEto>();
        });
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            unitOfWork.Enlist(context);
            var doc = new PipelineDoc { Id = 3101, Title = "v1" };
            context.Docs.Add(doc);
            await unitOfWork.SaveChangesAsync(token);
            Assert.Empty(transport.Published);

            doc.Title = "v2";
            await unitOfWork.SaveChangesAsync(token);
            Assert.Empty(transport.Published);
            await unitOfWork.CommitAsync(token);
        }

        Assert.Equal(2, transport.Published.Count);
        Assert.Equal(
            MotteIntegrationEventName.For<EntityCreatedEto<PipelineDocEto>>(),
            transport.Published[0].EventName);
        Assert.Equal(
            MotteIntegrationEventName.For<EntityUpdatedEto<PipelineDocEto>>(),
            transport.Published[1].EventName);
        var created = Assert.IsType<EntityCreatedEto<PipelineDocEto>>(
            MotteEventJson.DeserializePayload(
                transport.Published[0].Payload,
                typeof(EntityCreatedEto<PipelineDocEto>)));
        var updated = Assert.IsType<EntityUpdatedEto<PipelineDocEto>>(
            MotteEventJson.DeserializePayload(
                transport.Published[1].Payload,
                typeof(EntityUpdatedEto<PipelineDocEto>)));
        Assert.Equal("v1", created.Entity.Title);
        Assert.Equal("v2", updated.Entity.Title);
    }

    [Fact]
    public async Task DirectDistributedEventDoesNotPublishWhenATransactionalUnitOfWorkRollsBack()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, services =>
        {
            services.AddMotteObjectMapper<PipelineDoc, PipelineDocEto, PipelineDocEtoMapper>();
        }, options =>
        {
            options.AutoEventSelectors.Add<PipelineDoc>();
            options.EtoMappings.Add<PipelineDoc, PipelineDocEto>();
        });
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            unitOfWork.Enlist(context);
            context.Docs.Add(new PipelineDoc { Id = 3201, Title = "rolled" });
            await unitOfWork.SaveChangesAsync(token);
            Assert.Empty(transport.Published);
            await unitOfWork.RollbackAsync(token);
        }

        Assert.Empty(transport.Published);
    }

    [Fact]
    public async Task ConfiguredEtoMappingWithoutMapperFailsWithAnActionableError()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, configureEvents: options =>
        {
            options.AutoEventSelectors.Add<PipelineDoc>();
            options.EtoMappings.Add<PipelineDoc, PipelineDocEto>();
        });
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<PipelineDbContext>();
        context.Docs.Add(new PipelineDoc { Id = 3301, Title = "missing-mapper" });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Contains("IMotteObjectMapper", exception.Message, StringComparison.Ordinal);
        Assert.Contains("AddMotteObjectMapper", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EntityToEtoMapperFallsBackToEntityEtoWithoutConfiguredMapping()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal);
        using var scope = provider.CreateScope();
        var mapper = scope.ServiceProvider.GetRequiredService<IEntityToEtoMapper>();

        var mapped = Assert.IsType<EntityEto>(mapper.Map(new PipelineDoc { Id = 4001, Title = "fallback" }));
        Assert.Equal(typeof(PipelineDoc).FullName, mapped.EntityType);
        Assert.Equal("4001", mapped.KeysAsString);
        Assert.Null(mapper.Map(new object()));
    }

    [Fact]
    public void EntityDistributedSelectorsSupportAddMatchAndRemove()
    {
        var options = new MotteDistributedEntityEventOptions();
        options.AutoEventSelectors.Add<PipelineDoc>();
        Assert.True(options.AutoEventSelectors.IsMatch(typeof(PipelineDoc)));
        Assert.False(options.AutoEventSelectors.IsMatch(typeof(string)));

        options.AutoEventSelectors.Remove<PipelineDoc>();
        Assert.False(options.AutoEventSelectors.IsMatch(typeof(PipelineDoc)));

        options.AutoEventSelectors.AddNamespace("Motte.Core.Tests");
        Assert.True(options.AutoEventSelectors.IsMatch(typeof(PipelineDoc)));
        options.AutoEventSelectors.RemoveByName("Namespace:Motte.Core.Tests");
        Assert.False(options.AutoEventSelectors.IsMatch(typeof(PipelineDoc)));

        options.AutoEventSelectors.AddNamespace("System.Collection");
        Assert.False(options.AutoEventSelectors.IsMatch(typeof(List<int>)));
        options.AutoEventSelectors.RemoveByName("Namespace:System.Collection");

        options.AutoEventSelectors.AddAll();
        Assert.True(options.AutoEventSelectors.IsMatch(typeof(PipelineDoc)));
        Assert.True(options.AutoEventSelectors.RemoveByName(AutoEntityDistributedEventSelectorListExtensions.AllEntitiesSelectorName));
        options.AutoEventSelectors.Add("custom", static type => type == typeof(PipelineDoc));
        Assert.Equal("custom", Assert.Single(options.AutoEventSelectors).Name);
    }

    [Fact]
    public async Task EntitySynchronizerAppliesCreatedUpdatedAndDeletedEtos()
    {
        var transport = new RecordingTransport();
        var journal = new Journal();
        using var provider = await BuildProviderAsync(transport, journal, services =>
        {
            services.AddMotteObjectMapper<PipelineDocEto, PipelineDoc, PipelineDocFromEtoMapper>();
            services.AddMotteObjectUpdater<PipelineDocEto, PipelineDoc, PipelineDocEtoUpdater>();
        });
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var dispatcher = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventDispatcher>();
            await dispatcher.DispatchAsync(
                Envelope(new EntityCreatedEto<PipelineDocEto>(new PipelineDocEto { Id = 5001, Title = "created" })),
                token);
        }

        using (var scope = provider.CreateScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<IRepository<PipelineDoc, long>>()
                .FindAsync(5001, token);
            Assert.NotNull(row);
            Assert.Equal("created", row.Title);

            var dispatcher = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventDispatcher>();
            await dispatcher.DispatchAsync(
                Envelope(new EntityUpdatedEto<PipelineDocEto>(new PipelineDocEto { Id = 5001, Title = "updated" })),
                token);
        }

        using (var scope = provider.CreateScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<IRepository<PipelineDoc, long>>()
                .FindAsync(5001, token);
            Assert.NotNull(row);
            Assert.Equal("updated", row.Title);

            var dispatcher = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventDispatcher>();
            await dispatcher.DispatchAsync(
                Envelope(new EntityDeletedEto<PipelineDocEto>(new PipelineDocEto { Id = 5001, Title = "updated" })),
                token);
        }

        using var witness = provider.CreateScope();
        Assert.Null(await witness.ServiceProvider.GetRequiredService<IRepository<PipelineDoc, long>>()
            .FindAsync(5001, token));
    }

    static MotteEventEnvelope Envelope<TEvent>(TEvent eventData)
        where TEvent : IMotteIntegrationEvent
        => new()
        {
            MessageId = Guid.NewGuid().ToString("N"),
            EventName = MotteIntegrationEventName.For<TEvent>(),
            EventVersion = MotteIntegrationEventName.CurrentVersion,
            Payload = MotteEventJson.SerializePayload(eventData, typeof(TEvent)),
            OccurredAtUtc = DateTime.UtcNow,
        };

    async Task<ServiceProvider> BuildProviderAsync(
        RecordingTransport transport,
        Journal journal,
        Action<IServiceCollection>? configureServices = null,
        Action<MotteDistributedEntityEventOptions>? configureEvents = null,
        bool useOutbox = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton(journal);
        services.AddSingleton<IMotteEventTransport>(transport);
        if (useOutbox)
        {
            services.AddMotteApplication<EntityChangeOutboxHostModule>();
        }
        else
        {
            services.AddMotteApplication<EntityChangeHostModule>();
        }
        services.AddScoped<PipelineDbContext>();
        services.AddScoped<IRepository<PipelineDoc, long>>(static sp => new MotteRepository<PipelineDbContext, PipelineDoc, long>(
            sp.GetRequiredService<PipelineDbContext>(),
            sp.GetRequiredService<IMotteUnitOfWorkManager>()));
        services.Configure<MotteQuickSqlOptions>(static options => options.ApplyTenantFilters = false);
        if (configureEvents is not null)
        {
            services.Configure(configureEvents);
        }

        services.AddSingleton<IQuickSqlSchemaContributor>(new PipelineSchemaContributor());
        configureServices?.Invoke(services);
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_database}", static builder =>
        {
            builder.SchemaSync = SchemaSyncPolicy.Execute;
            builder.ForceSchemaSync = true;
        });

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await MotteQuickSqlSchema.SyncStructureAsync(provider, TestContext.Current.CancellationToken);
        return provider;
    }
}

[Table("PipelineDoc")]
public sealed class PipelineDoc : FullAuditedAggregateRootWithUserNames<long>, Motte.Data.ITenantEntity
{
    public long? TenantId { get; set; }

    public string Title { get; set; } = string.Empty;
}

sealed class PipelineDbContext(QuickSqlOrm orm, IServiceProvider services) : MotteDbContext(orm, services)
{
    public DbSet<PipelineDoc> Docs => Set<PipelineDoc>();
}

sealed class PipelineSchemaContributor : IQuickSqlSchemaContributor
{
    public void RegisterEntities(QuickSqlOrm orm) => orm.Schemas.Contract<PipelineDoc>();
}

public sealed class PipelineDocEto : EntityEto<long>, Motte.Data.ITenantEntity
{
    public long? TenantId { get; set; }

    public string Title { get; set; } = string.Empty;
}

public sealed class PipelineDocEtoMapper : IMotteObjectMapper<PipelineDoc, PipelineDocEto>
{
    public PipelineDocEto Map(PipelineDoc source) => new()
    {
        Id = source.Id,
        TenantId = source.TenantId,
        Title = source.Title,
    };
}

public sealed class PipelineDocFromEtoMapper : IMotteObjectMapper<PipelineDocEto, PipelineDoc>
{
    public PipelineDoc Map(PipelineDocEto source) => new()
    {
        Id = source.Id,
        TenantId = source.TenantId,
        Title = source.Title,
    };
}

public sealed class PipelineDocEtoUpdater : IMotteObjectUpdater<PipelineDocEto, PipelineDoc>
{
    public void Map(PipelineDocEto source, PipelineDoc destination)
    {
        destination.TenantId = source.TenantId;
        destination.Title = source.Title;
    }
}

// Public nested type so the convention scan discovers the three inherited event contracts.
public sealed class PipelineDocSynchronizer(
    IMotteObjectMapper<PipelineDocEto, PipelineDoc> mapper,
    IMotteObjectUpdater<PipelineDocEto, PipelineDoc> updater,
    Motte.Domain.Repositories.IRepository<PipelineDoc, long> repository)
    : EntitySynchronizer<PipelineDoc, long, PipelineDocEto>(mapper, updater, repository);

sealed class RecordingTransport : IMotteEventTransport
{
    readonly List<MotteEventEnvelope> _published = [];

    public IReadOnlyList<MotteEventEnvelope> Published
    {
        get
        {
            lock (_published)
            {
                return [.. _published];
            }
        }
    }

    public ValueTask PublishAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        lock (_published)
        {
            _published.Add(envelope);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask PublishManyAsync(
        IReadOnlyList<MotteEventEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        lock (_published)
        {
            _published.AddRange(envelopes);
        }

        return ValueTask.CompletedTask;
    }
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
}

sealed class CreatedHandler(Journal journal) : IMotteDomainEventHandler<EntityCreatedEventData<PipelineDoc>>
{
    public ValueTask HandleAsync(EntityCreatedEventData<PipelineDoc> eventData, CancellationToken cancellationToken)
    {
        journal.Add($"created:{eventData.Entity.Id}:{eventData.Entity.Title}");
        return ValueTask.CompletedTask;
    }
}

sealed class UpdatedHandler(Journal journal) : IMotteDomainEventHandler<EntityUpdatedEventData<PipelineDoc>>
{
    public ValueTask HandleAsync(EntityUpdatedEventData<PipelineDoc> eventData, CancellationToken cancellationToken)
    {
        journal.Add($"updated:{eventData.Entity.Id}:{eventData.Entity.Title}");
        return ValueTask.CompletedTask;
    }
}

sealed class DeletedHandler(Journal journal) : IMotteDomainEventHandler<EntityDeletedEventData<PipelineDoc>>
{
    public ValueTask HandleAsync(EntityDeletedEventData<PipelineDoc> eventData, CancellationToken cancellationToken)
    {
        journal.Add($"deleted:{eventData.Entity.Id}:{eventData.Entity.Title}");
        return ValueTask.CompletedTask;
    }
}

sealed class ChangedHandler(Journal journal) : IMotteDomainEventHandler<EntityChangedEventData<PipelineDoc>>
{
    public ValueTask HandleAsync(EntityChangedEventData<PipelineDoc> eventData, CancellationToken cancellationToken)
    {
        journal.Add($"changed:{eventData.Entity.Id}:{eventData.Entity.Title}");
        return ValueTask.CompletedTask;
    }
}

[DependsOn(typeof(MotteQuickSqlModule), typeof(MotteEventBusModule))]
sealed class EntityChangeHostModule : MotteModule;

[DependsOn(typeof(MotteEventBusQuickSqlModule))]
sealed class EntityChangeOutboxHostModule : MotteModule;

