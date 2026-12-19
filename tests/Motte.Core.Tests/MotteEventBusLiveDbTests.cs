using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Motte.EventBus;
using Motte.EventBus.QuickSql;
using Motte.Modularity;
using Motte.QuickSql;
using Motte.Uow;
using QuickSql;
using QuickSql.Schema;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Runs the outbox/inbox tables and runners against the live PostgreSQL and MySQL targets: the schema,
/// column widths and transactional claim/mark paths are provider-sensitive, so SQLite alone is not proof.
/// </summary>
public sealed class MotteEventBusLiveDbTests
{
    /// <summary>The providers this book exercises when the live switch is on.</summary>
    public static TheoryData<DbKind> ConfiguredTargets { get; } = new(DbKind.PostgreSql, DbKind.MySql);

    static void RequireLiveSwitch()
    {
        if (Environment.GetEnvironmentVariable("MOTTE_LIVE_DB") != "1")
        {
            Assert.Skip("跨 Provider 活靶默认关：设 MOTTE_LIVE_DB=1 开启（见 docs/testing.md）。");
        }
    }

    static MotteEventEnvelope Envelope(string messageId, LiveBoxEvent eventData) => new()
    {
        MessageId = messageId,
        EventName = MotteIntegrationEventName.For<LiveBoxEvent>(),
        EventVersion = MotteIntegrationEventName.CurrentVersion,
        Payload = MotteEventJson.SerializePayload(eventData, typeof(LiveBoxEvent)),
        OccurredAtUtc = DateTime.UtcNow,
    };

    static async Task ClearAsync(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var orm = scope.ServiceProvider.GetRequiredService<QuickSqlOrm>();
        var token = TestContext.Current.CancellationToken;
        foreach (var row in await orm.Select<MotteEventOutboxRecord>().ToListAsync(token))
        {
            await orm.Delete<MotteEventOutboxRecord>()
                .Where(candidate => candidate.MessageId == row.MessageId)
                .ExecuteAffrowsAsync(token);
        }

        foreach (var row in await orm.Select<MotteEventInboxRecord>().ToListAsync(token))
        {
            await orm.Delete<MotteEventInboxRecord>()
                .Where(candidate => candidate.MessageId == row.MessageId)
                .ExecuteAffrowsAsync(token);
        }
    }

    [Theory]
    [MemberData(nameof(ConfiguredTargets))]
    public async Task OutboxAndInbox_RunAgainstLiveProvider(DbKind kind)
    {
        RequireLiveSwitch();
        await LiveDbTargets.SkipUnlessAvailableAsync(kind);
        var token = TestContext.Current.CancellationToken;
        var prefix = "live-" + Guid.NewGuid().ToString("N")[..8];
        var transport = new LiveTransport();
        var journal = new LiveBoxJournal();
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton(journal);
        services.AddSingleton(transport);
        services.AddSingleton<IMotteEventTransport>(static provider => provider.GetRequiredService<LiveTransport>());
        services.AddMotteApplication<LiveEventBoxModule>();
        services.AddMotteQuickSqlOrm(kind, LiveDbTargets.Connection(kind)!, builder =>
        {
            builder.SchemaSync = SchemaSyncPolicy.Execute;
            builder.ForceSchemaSync = true;
        });
        services.AddMotteIntegrationEventHandler<LiveBoxEvent, LiveBoxHandler>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        try
        {
            await MotteQuickSqlSchema.SyncStructureAsync(provider, token);
            await ClearAsync(provider);

            using (var scope = provider.CreateScope())
            {
                var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
                await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
                await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                    .PublishAsync(new LiveBoxEvent(prefix), token);
                await unitOfWork.CommitAsync(token);
            }

            Assert.Equal(1, await provider.GetRequiredService<MotteEventOutboxRunner>().RunOnceAsync(token));
            Assert.Single(transport.Published);
            using (var verify = provider.CreateScope())
            {
                Assert.Equal(0, await verify.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                    .Select<MotteEventOutboxRecord>().CountAsync(token));
            }

            using (var scope = provider.CreateScope())
            {
                var inbox = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventInbox>();
                var envelope = Envelope(prefix + "-in", new LiveBoxEvent(prefix));
                Assert.True(await inbox.EnqueueAsync(envelope, token));
                Assert.False(await inbox.EnqueueAsync(envelope, token));
            }

            Assert.Equal(1, await provider.GetRequiredService<MotteEventInboxRunner>().RunOnceAsync(token));
            Assert.Equal([prefix], journal.Entries.ToArray());
            using (var verify = provider.CreateScope())
            {
                var row = Assert.Single(await verify.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                    .Select<MotteEventInboxRecord>().ToListAsync(token), candidate => candidate.MessageId == prefix + "-in");
                Assert.Equal(1, row.Status);
            }
        }
        finally
        {
            await ClearAsync(provider);
        }
    }

    public sealed record LiveBoxEvent(string Name) : IMotteIntegrationEvent;

    sealed class LiveBoxJournal
    {
        readonly ConcurrentQueue<string> _entries = new();

        public IReadOnlyCollection<string> Entries => _entries;

        public void Add(string entry) => _entries.Enqueue(entry);
    }

    sealed class LiveBoxHandler(LiveBoxJournal journal) : IMotteIntegrationEventHandler<LiveBoxEvent>
    {
        public ValueTask HandleAsync(LiveBoxEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add(eventData.Name);
            return ValueTask.CompletedTask;
        }
    }

    sealed class LiveTransport : IMotteEventTransport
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

    [DependsOn(typeof(MotteEventBusQuickSqlModule), typeof(MotteQuickSqlModule))]
    sealed class LiveEventBoxModule : MotteModule;
}
