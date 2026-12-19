using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuickSql;
using QuickSql.Schema;
using Motte.Diagnostics;
using Motte.EventBus;
using Motte.EventBus.QuickSql;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.QuickSql;
using Motte.Uow;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins database-per-tenant routing for the event boxes: the outbox row follows the publishing tenant's
/// database, the inbox row follows the envelope's tenant even when the consumer scope started without one,
/// and both runners sweep the shared database and every dedicated tenant database.
/// </summary>
public sealed class MotteEventBusTenantDbTests : IDisposable
{
    static readonly TenantInfo SharedTenant = new(1, "shared", "Shared");
    static readonly TenantInfo BrokenTenant = new(
        4,
        "broken",
        "Broken",
        TenantStorageMode.DatabasePerTenant,
        "brokendb");
    static readonly TenantInfo DedicatedTenant = new(
        3,
        "dedicated",
        "Dedicated",
        TenantStorageMode.DatabasePerTenant,
        "tenantdb");

    readonly string _sharedDatabase = Path.Combine(Path.GetTempPath(), $"motte-eventbox-shared-{Guid.NewGuid():N}.db");
    readonly string _tenantDatabase = Path.Combine(Path.GetTempPath(), $"motte-eventbox-tenant-{Guid.NewGuid():N}.db");
    readonly string _brokenDatabase = Path.Combine(Path.GetTempPath(), $"motte-eventbox-broken-{Guid.NewGuid():N}.db");
    readonly TenantJournal _journal = new();
    readonly RecordingTransport _transport = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _sharedDatabase, _tenantDatabase, _brokenDatabase })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    ServiceProvider BuildProvider(bool includeBrokenTenant = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton(_journal);
        services.AddSingleton(_transport);
        services.AddSingleton<IMotteEventTransport>(static provider => provider.GetRequiredService<RecordingTransport>());
        services.AddMotteApplication<TenantEventHostModule>();
        services.Configure<MotteMultiTenancyOptions>(options =>
        {
            options.Tenants.Add(new TenantDefinition { Id = SharedTenant.Id, Key = SharedTenant.Key, Name = SharedTenant.Name });
            if (includeBrokenTenant)
            {
                options.Tenants.Add(new TenantDefinition
                {
                    Id = BrokenTenant.Id,
                    Key = BrokenTenant.Key,
                    Name = BrokenTenant.Name,
                    StorageMode = TenantStorageMode.DatabasePerTenant,
                    ConnectionStringName = BrokenTenant.ConnectionStringName,
                });
            }

            options.Tenants.Add(new TenantDefinition
            {
                Id = DedicatedTenant.Id,
                Key = DedicatedTenant.Key,
                Name = DedicatedTenant.Name,
                StorageMode = TenantStorageMode.DatabasePerTenant,
                ConnectionStringName = DedicatedTenant.ConnectionStringName,
            });
        });
        if (includeBrokenTenant)
        {
            File.WriteAllText(_brokenDatabase, "not a database");
            services.Configure<MotteQuickSqlOptions>(options =>
                options.TenantConnectionStrings[BrokenTenant.ConnectionStringName!] = $"Data Source={_brokenDatabase}");
        }

        services.Configure<MotteQuickSqlOptions>(options =>
            options.TenantConnectionStrings[DedicatedTenant.ConnectionStringName!] = $"Data Source={_tenantDatabase}");
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_sharedDatabase}", builder =>
        {
            builder.SchemaSync = SchemaSyncPolicy.Execute;
            builder.ForceSchemaSync = true;
        });
        services.AddMotteIntegrationEventHandler<TenantBoxEvent, TenantBoxHandler>();

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var token = TestContext.Current.CancellationToken;
        MotteQuickSqlSchema.SyncStructureAsync(provider, token).GetAwaiter().GetResult();
        using var scope = provider.CreateScope();
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(DedicatedTenant))
        {
            MotteQuickSqlSchema.SyncStructureAsync(scope.ServiceProvider, token).GetAwaiter().GetResult();
        }

        return provider;
    }

    static MotteEventEnvelope Envelope(string messageId, TenantBoxEvent eventData, long? tenantId) => new()
    {
        MessageId = messageId,
        EventName = MotteIntegrationEventName.For<TenantBoxEvent>(),
        EventVersion = MotteIntegrationEventName.CurrentVersion,
        Payload = MotteEventJson.SerializePayload(eventData, typeof(TenantBoxEvent)),
        TenantId = tenantId,
        OccurredAtUtc = DateTime.UtcNow,
    };

    static async Task<int> CountAsync<T>(ServiceProvider provider, TenantInfo? tenant) where T : class
    {
        using var scope = provider.CreateScope();
        using var change = scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(tenant);
        return await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<T>().CountAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OutboxAndInboxRowsRouteToTheTenantDatabaseAndRunnersReachBothDatabases()
    {
        using var provider = BuildProvider();
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(DedicatedTenant))
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new TenantBoxEvent("dedicated-out"), token);
            await unitOfWork.CommitAsync(token);
        }

        using (var scope = provider.CreateScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(SharedTenant))
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new TenantBoxEvent("shared-out"), token);
            await unitOfWork.CommitAsync(token);
        }

        Assert.Equal(1, await CountAsync<MotteEventOutboxRecord>(provider, null));
        Assert.Equal(1, await CountAsync<MotteEventOutboxRecord>(provider, DedicatedTenant));

        Assert.Equal(2, await provider.GetRequiredService<MotteEventOutboxRunner>().RunOnceAsync(token));
        Assert.Equal(2, _transport.Published.Count);
        Assert.Equal(0, await CountAsync<MotteEventOutboxRecord>(provider, null));
        Assert.Equal(0, await CountAsync<MotteEventOutboxRecord>(provider, DedicatedTenant));

        // The receiver is resolved before the envelope's tenant is known, as a broker consumer does.
        using (var scope = provider.CreateScope())
        {
            var receiver = scope.ServiceProvider.GetRequiredService<IMotteEventReceiver>();
            await receiver.ReceiveAsync(
                Envelope("tenant-inbox-1", new TenantBoxEvent("dedicated-in"), DedicatedTenant.Id), token);
        }

        Assert.Equal(0, await CountAsync<MotteEventInboxRecord>(provider, null));
        Assert.Equal(1, await CountAsync<MotteEventInboxRecord>(provider, DedicatedTenant));

        Assert.Equal(1, await provider.GetRequiredService<MotteEventInboxRunner>().RunOnceAsync(token));
        Assert.Equal(["dedicated-in:3"], _journal.Entries.ToArray());
        Assert.Equal(0, await CountAsync<MotteEventInboxRecord>(provider, null));
        using (var scope = provider.CreateScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(DedicatedTenant))
        {
            var row = Assert.Single(await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Select<MotteEventInboxRecord>().ToListAsync(token));
            Assert.Equal(1, row.Status);
        }
    }

    [Fact]
    public async Task BacklogGaugesSumPendingRowsAcrossTheSharedAndTenantDatabases()
    {
        await using var provider = BuildProvider();
        var token = TestContext.Current.CancellationToken;
        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>().Insert(new MotteEventOutboxRecord
            {
                MessageId = "shared-pending",
                EventName = "x",
                Payload = "{}",
                CreatedAtUtc = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(token);
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>().Insert(new MotteEventInboxRecord
            {
                MessageId = "shared-inbox",
                EventName = "x",
                Payload = "{}",
                ReceivedAtUtc = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(token);
        }

        using (var scope = provider.CreateScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(DedicatedTenant))
        {
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>().Insert(new MotteEventOutboxRecord
            {
                MessageId = "tenant-pending",
                EventName = "x",
                Payload = "{}",
                TenantId = DedicatedTenant.Id,
                CreatedAtUtc = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(token);
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>().Insert(new MotteEventInboxRecord
            {
                MessageId = "tenant-inbox",
                EventName = "x",
                Payload = "{}",
                TenantId = DedicatedTenant.Id,
                ReceivedAtUtc = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(token);
        }

        var hosted = provider.GetServices<IHostedService>().ToArray();
        long outboxPending = -1;
        long inboxPending = -1;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (string.Equals(instrument.Meter.Name, MotteDiagnostics.Name, StringComparison.Ordinal))
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
        {
            if (instrument.Name == "motte.eventbus.outbox_pending")
            {
                outboxPending = value;
            }
            else if (instrument.Name == "motte.eventbus.inbox_pending")
            {
                inboxPending = value;
            }
        });
        listener.Start();
        try
        {
            foreach (var service in hosted)
            {
                await service.StartAsync(token);
            }

            listener.RecordObservableInstruments();
        }
        finally
        {
            foreach (var service in hosted)
            {
                await service.StopAsync(CancellationToken.None);
            }
        }

        Assert.Equal(2, outboxPending);
        Assert.Equal(2, inboxPending);
    }

    [Fact]
    public async Task ABrokenTenantDatabaseDoesNotStarveOtherTargets()
    {
        await using var provider = BuildProvider(includeBrokenTenant: true);
        var token = TestContext.Current.CancellationToken;
        using (var scope = provider.CreateScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(DedicatedTenant))
        {
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>().Insert(new MotteEventOutboxRecord
            {
                MessageId = "dedicated-before-broken",
                EventName = "x",
                Payload = "{}",
                TenantId = DedicatedTenant.Id,
                CreatedAtUtc = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(token);
        }

        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await provider.GetRequiredService<MotteEventOutboxRunner>().RunOnceAsync(token));
        Assert.Single(_transport.Published);
        Assert.Equal(0, await CountAsync<MotteEventOutboxRecord>(provider, DedicatedTenant));

        using (var scope = provider.CreateScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(DedicatedTenant))
        {
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>().Insert(new MotteEventInboxRecord
            {
                MessageId = "dedicated-inbox-before-broken",
                EventName = MotteIntegrationEventName.For<TenantBoxEvent>(),
                EventVersion = MotteIntegrationEventName.CurrentVersion,
                Payload = MotteEventJson.SerializePayload(new TenantBoxEvent("after-broken"), typeof(TenantBoxEvent)),
                TenantId = DedicatedTenant.Id,
                OccurredAtUtc = DateTime.UtcNow,
                ReceivedAtUtc = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(token);
        }

        await Assert.ThrowsAnyAsync<Exception>(async () =>
            await provider.GetRequiredService<MotteEventInboxRunner>().RunOnceAsync(token));
        Assert.Equal(["after-broken:3"], _journal.Entries.ToArray());
        using (var scope = provider.CreateScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(DedicatedTenant))
        {
            var row = Assert.Single(await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Select<MotteEventInboxRecord>().ToListAsync(token));
            Assert.Equal(1, row.Status);
        }
    }

    public sealed record TenantBoxEvent(string Name) : IMotteIntegrationEvent;

    sealed class TenantJournal
    {
        readonly ConcurrentQueue<string> _entries = new();

        public IReadOnlyCollection<string> Entries => _entries;

        public void Add(string entry) => _entries.Enqueue(entry);
    }

    sealed class TenantBoxHandler(TenantJournal journal, ICurrentTenant? currentTenant)
        : IMotteIntegrationEventHandler<TenantBoxEvent>
    {
        public ValueTask HandleAsync(TenantBoxEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add($"{eventData.Name}:{currentTenant?.Tenant?.Id}");
            return ValueTask.CompletedTask;
        }
    }

    sealed class RecordingTransport : IMotteEventTransport
    {
        readonly ConcurrentQueue<MotteEventEnvelope> _published = new();

        public IReadOnlyCollection<MotteEventEnvelope> Published => _published;

        public ValueTask PublishAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
        {
            _published.Enqueue(envelope);
            return ValueTask.CompletedTask;
        }

        public ValueTask PublishManyAsync(IReadOnlyList<MotteEventEnvelope> envelopes, CancellationToken cancellationToken = default)
        {
            foreach (var envelope in envelopes)
            {
                PublishAsync(envelope, cancellationToken);
            }

            return ValueTask.CompletedTask;
        }
    }

    [DependsOn(typeof(MotteEventBusQuickSqlModule), typeof(MotteQuickSqlModule), typeof(MotteMultiTenancyModule))]
    sealed class TenantEventHostModule : MotteModule;
}
