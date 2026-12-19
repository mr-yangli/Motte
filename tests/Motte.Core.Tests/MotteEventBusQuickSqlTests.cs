using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QuickSql;
using QuickSql.Schema;
using Motte.EventBus;
using Motte.EventBus.QuickSql;
using Motte.Modularity;
using Motte.QuickSql;
using Motte.Uow;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the outbox and inbox gates from docs/messaging.md P2 on SQLite: the outbox row joins the business
/// transaction, the dispatcher deletes only after a confirmed publish, and the inbox de-duplicates by message
/// id, commits the processed mark with the handler's writes, and retries or discards failures.
/// </summary>
public sealed class MotteEventBusQuickSqlTests : IDisposable
{
    readonly string _database = Path.Combine(Path.GetTempPath(), $"motte-eventbox-{Guid.NewGuid():N}.db");
    readonly RecordingTransport _transport = new();

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_database))
        {
            File.Delete(_database);
        }
    }

    ServiceProvider BuildProvider(
        Action<IServiceCollection>? configureServices = null,
        Action<MotteEventBusOptions>? configureOptions = null,
        Action<MotteRetentionOptions>? configureRetention = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton(_transport);
        services.AddSingleton<IMotteEventTransport>(static provider => provider.GetRequiredService<RecordingTransport>());
        services.AddMotteApplication<EventBoxHostModule>();
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_database}", schema =>
        {
            schema.SchemaSync = SchemaSyncPolicy.Execute;
            schema.ForceSchemaSync = true;
        });
        if (configureOptions is not null)
        {
            services.Configure(configureOptions);
        }

        if (configureRetention is not null)
        {
            services.Configure(configureRetention);
        }

        configureServices?.Invoke(services);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        MotteQuickSqlSchema.SyncStructureAsync(provider, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        return provider;
    }

    static MotteEventEnvelope Envelope(string messageId, BoxIntegrationEvent eventData) => new()
    {
        MessageId = messageId,
        EventName = MotteIntegrationEventName.For<BoxIntegrationEvent>(),
        EventVersion = MotteIntegrationEventName.CurrentVersion,
        Payload = MotteEventJson.SerializePayload(eventData, typeof(BoxIntegrationEvent)),
        OccurredAtUtc = DateTime.UtcNow,
    };

    async Task<int> CountAsync<T>(ServiceProvider provider) where T : class
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<T>().CountAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OutboxRowCommitsAndRollsBackWithTheBusinessTransaction()
    {
        using var provider = BuildProvider();
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            var bus = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
            {
                await bus.PublishAsync(new BoxIntegrationEvent("rolled-back"), token);
                await unitOfWork.RollbackAsync(token);
            }
        }

        Assert.Equal(0, await CountAsync<MotteEventOutboxRecord>(provider));
        Assert.Empty(_transport.Published);

        string committedId;
        using (var scope = provider.CreateScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>();
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            await bus.PublishAsync(new BoxIntegrationEvent("kept"), token);
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Select<MotteEventOutboxRecord>().CountAsync(token));
            await unitOfWork.CommitAsync(token);
            committedId = Assert.Single(await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Select<MotteEventOutboxRecord>().ToListAsync(token)).MessageId;
        }

        Assert.Equal(1, await CountAsync<MotteEventOutboxRecord>(provider));
        Assert.Empty(_transport.Published);

        var sent = await provider.GetRequiredService<MotteEventOutboxRunner>().RunOnceAsync(token);
        Assert.Equal(1, sent);
        var envelope = Assert.Single(_transport.Published);
        Assert.Equal(committedId, envelope.MessageId);
        Assert.Contains("kept", envelope.Payload, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync<MotteEventOutboxRecord>(provider));
    }

    [Fact]
    public async Task PublishWithoutAUnitOfWorkBypassesTheOutbox()
    {
        using var provider = BuildProvider();
        var token = TestContext.Current.CancellationToken;
        using var scope = provider.CreateScope();

        await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
            .PublishAsync(new BoxIntegrationEvent("direct"), token);

        Assert.Single(_transport.Published);
        Assert.Equal(0, await CountAsync<MotteEventOutboxRecord>(provider));
    }

    [Fact]
    public async Task OutboxFailureBacksOffThenAbandonsAfterMaxAttempts()
    {
        using var provider = BuildProvider(configureOptions: options =>
        {
            options.OutboxMaxAttempts = 2;
            options.OutboxRetryDelay = TimeSpan.FromMinutes(5);
        });
        var token = TestContext.Current.CancellationToken;
        _transport.ThrowOnPublish = true;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new BoxIntegrationEvent("failing"), token);
            await unitOfWork.CommitAsync(token);
        }

        var runner = provider.GetRequiredService<MotteEventOutboxRunner>();
        Assert.Equal(0, await runner.RunOnceAsync(token));
        var record = Assert.Single(await OutboxRowsAsync(provider));
        Assert.Equal(1, record.Attempts);
        Assert.Equal(0, record.Status);
        Assert.True(record.NextAttemptAt > DateTime.UtcNow);

        // Bring the retry time forward without sleeping five minutes.
        using (var scope = provider.CreateScope())
        {
            var orm = scope.ServiceProvider.GetRequiredService<QuickSqlOrm>();
            await orm.Update<MotteEventOutboxRecord>()
                .Set(row => row.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1))
                .Where(row => row.MessageId == record.MessageId)
                .ExecuteAffrowsAsync(token);
        }

        Assert.Equal(0, await runner.RunOnceAsync(token));
        var abandoned = Assert.Single(await OutboxRowsAsync(provider));
        Assert.Equal(2, abandoned.Attempts);
        Assert.Equal(1, abandoned.Status);
        Assert.Equal(2, _transport.PublishAttempts);

        // Abandoned rows are no longer picked up, even once due.
        Assert.Equal(0, await runner.RunOnceAsync(token));
    }

    [Fact]
    public async Task AnOutboxLeaseHeldElsewhereStopsASecondDispatcher()
    {
        using var provider = BuildProvider();
        var token = TestContext.Current.CancellationToken;

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new BoxIntegrationEvent("leased"), token);
            await unitOfWork.CommitAsync(token);
        }

        using var holder = provider.CreateScope();
        var gate = holder.ServiceProvider.GetRequiredService<IMotteRetentionGate>();
        var permit = await gate.TryAcquireAsync("eventbus:outbox", TimeSpan.FromSeconds(30), token);
        Assert.NotNull(permit);

        var runner = provider.GetRequiredService<MotteEventOutboxRunner>();
        Assert.Equal(0, await runner.RunOnceAsync(token));
        Assert.Empty(_transport.Published);

        await gate.ReleaseAsync(permit!, token);
        Assert.Equal(1, await runner.RunOnceAsync(token));
        Assert.Single(_transport.Published);
    }

    [Fact]
    public async Task TwoConcurrentDispatchersPublishTheRowOnlyOnce()
    {
        using var provider = BuildProvider();
        var token = TestContext.Current.CancellationToken;
        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: token);
            await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventBus>()
                .PublishAsync(new BoxIntegrationEvent("once"), token);
            await unitOfWork.CommitAsync(token);
        }

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _transport.HoldPublish = release.Task;
        var runner = provider.GetRequiredService<MotteEventOutboxRunner>();
        var first = Task.Run(async () => await runner.RunOnceAsync(token), token);
        await _transport.PublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), token);

        // The first dispatcher holds the lease while it is mid-publish, so the second must not take the row.
        Assert.Equal(0, await runner.RunOnceAsync(token));
        release.SetResult();
        Assert.Equal(1, await first);
        Assert.Single(_transport.Published);
        Assert.Equal(1, _transport.PublishAttempts);
    }

    [Fact]
    public async Task InboxStorageFailureIsNotMistakenForADuplicate()
    {
        using var provider = BuildProvider();
        var token = TestContext.Current.CancellationToken;
        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>().Ado.ExecuteNonQueryAsync(
                "CREATE UNIQUE INDEX ux_inbox_eventname_probe ON MotteEventInbox(EventName);");
        }

        using var enqueueScope = provider.CreateScope();
        var inbox = enqueueScope.ServiceProvider.GetRequiredService<IMotteIntegrationEventInbox>();
        Assert.True(await inbox.EnqueueAsync(Envelope("first", new BoxIntegrationEvent("one")), token));
        var failure = await Assert.ThrowsAnyAsync<Exception>(async () =>
            await inbox.EnqueueAsync(Envelope("second", new BoxIntegrationEvent("two")), token));
        Assert.IsAssignableFrom<DbUpdateException>(failure);
        Assert.Equal(1, await CountAsync<MotteEventInboxRecord>(provider));
    }

    [Fact]
    public async Task InboxDeDuplicatesByMessageIdAndRunsHandlersOnce()
    {
        var journal = new BoxJournal();
        using var provider = BuildProvider(services =>
            services.AddMotteIntegrationEventHandler<BoxIntegrationEvent, JournalBoxHandler>()
                .AddSingleton(journal));
        var token = TestContext.Current.CancellationToken;
        var envelope = Envelope("dup-1", new BoxIntegrationEvent("hello"));

        using (var scope = provider.CreateScope())
        {
            var inbox = scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventInbox>();
            Assert.True(await inbox.EnqueueAsync(envelope, token));
            Assert.False(await inbox.EnqueueAsync(envelope, token));
        }

        Assert.Equal(1, await CountAsync<MotteEventInboxRecord>(provider));
        var runner = provider.GetRequiredService<MotteEventInboxRunner>();
        Assert.Equal(1, await runner.RunOnceAsync(token));

        Assert.Equal(["hello"], journal.Entries.ToArray());
        var row = Assert.Single(await InboxRowsAsync(provider));
        Assert.Equal(1, row.Status);
        Assert.True(row.CompletedAtUtc > DateTime.MinValue);

        // The duplicate is rejected again and the runner has nothing left to do.
        using (var scope = provider.CreateScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventInbox>().EnqueueAsync(envelope, token));
        }

        Assert.Equal(0, await runner.RunOnceAsync(token));
        Assert.Single(journal.Entries);
    }

    [Fact]
    public async Task InboxProcessedMarkCommitsWithTheHandlersWritesAndRollsBackOnFailure()
    {
        using var provider = BuildProvider(services =>
            services.AddMotteIntegrationEventHandler<BoxIntegrationEvent, WritingBoxHandler>());
        var token = TestContext.Current.CancellationToken;
        var envelope = Envelope("write-1", new BoxIntegrationEvent("good"));

        using (var scope = provider.CreateScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventInbox>().EnqueueAsync(envelope, token));
        }

        var runner = provider.GetRequiredService<MotteEventInboxRunner>();
        Assert.Equal(1, await runner.RunOnceAsync(token));
        Assert.Equal(1, await CountAsync<MotteEventOutboxRecord>(provider));
        Assert.Equal(1, (await InboxRowsAsync(provider)).Single().Status);

        // A failing handler's write must roll back together with the processed mark.
        using var failureProvider = BuildProvider(services =>
            services.AddMotteIntegrationEventHandler<BoxIntegrationEvent, WritingPoisonBoxHandler>());
        var failing = Envelope("write-2", new BoxIntegrationEvent("bad"));
        using (var scope = failureProvider.CreateScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventInbox>().EnqueueAsync(failing, token));
        }

        Assert.Equal(1, await failureProvider.GetRequiredService<MotteEventInboxRunner>().RunOnceAsync(token));
        var outboxAfterFailure = await OutboxRowsAsync(failureProvider);
        Assert.DoesNotContain(outboxAfterFailure, row => row.MessageId == "rolled-back-write");
        var failedRow = Assert.Single(await InboxRowsAsync(failureProvider), row => row.MessageId == "write-2");
        Assert.Equal(0, failedRow.Status);
        Assert.Equal(1, failedRow.RetryCount);
    }

    [Fact]
    public async Task InboxRetriesWithBackoffThenDiscards()
    {
        using var provider = BuildProvider(
            services => services.AddMotteIntegrationEventHandler<BoxIntegrationEvent, PoisonBoxHandler>(),
            options =>
            {
                options.InboxMaxRetryCount = 1;
                options.InboxRetryBaseDelay = TimeSpan.FromMinutes(10);
                options.InboxMaxRetryDelay = TimeSpan.FromHours(1);
            });
        var token = TestContext.Current.CancellationToken;
        using (var scope = provider.CreateScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IMotteIntegrationEventInbox>()
                .EnqueueAsync(Envelope("retry-1", new BoxIntegrationEvent("boom")), token));
        }

        var runner = provider.GetRequiredService<MotteEventInboxRunner>();
        Assert.Equal(1, await runner.RunOnceAsync(token));
        var first = Assert.Single(await InboxRowsAsync(provider));
        Assert.Equal(0, first.Status);
        Assert.Equal(1, first.RetryCount);
        Assert.True(first.NextAttemptAt > DateTime.UtcNow.AddMinutes(5));

        // Not due yet: a second pass leaves it alone.
        Assert.Equal(0, await runner.RunOnceAsync(token));

        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Update<MotteEventInboxRecord>()
                .Set(row => row.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1))
                .Where(row => row.MessageId == "retry-1")
                .ExecuteAffrowsAsync(token);
        }

        Assert.Equal(1, await runner.RunOnceAsync(token));
        var discarded = Assert.Single(await InboxRowsAsync(provider));
        Assert.Equal(2, discarded.Status);
        Assert.Equal(2, discarded.RetryCount);
        Assert.True(discarded.CompletedAtUtc > DateTime.MinValue);
    }

    [Fact]
    public async Task RetentionRemovesOldCompletedInboxAndAbandonedOutboxRows()
    {
        using var provider = BuildProvider(configureRetention: retention =>
        {
            retention.EventInboxRetention = TimeSpan.FromMinutes(1);
            retention.EventOutboxRetention = TimeSpan.FromMinutes(1);
        });
        var token = TestContext.Current.CancellationToken;
        var old = DateTime.UtcNow.AddHours(-1);
        using (var scope = provider.CreateScope())
        {
            var orm = scope.ServiceProvider.GetRequiredService<QuickSqlOrm>();
            await orm.Insert(new MotteEventInboxRecord
            {
                MessageId = "old-processed",
                EventName = "x",
                Payload = "{}",
                ReceivedAtUtc = old,
                Status = 1,
                CompletedAtUtc = old,
            }).ExecuteAffrowsAsync(token);
            await orm.Insert(new MotteEventInboxRecord
            {
                MessageId = "fresh-processed",
                EventName = "x",
                Payload = "{}",
                ReceivedAtUtc = DateTime.UtcNow,
                Status = 1,
                CompletedAtUtc = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(token);
            await orm.Insert(new MotteEventOutboxRecord
            {
                MessageId = "old-abandoned",
                EventName = "x",
                Payload = "{}",
                CreatedAtUtc = old,
                Status = 1,
                NextAttemptAt = old,
            }).ExecuteAffrowsAsync(token);
            await orm.Insert(new MotteEventOutboxRecord
            {
                MessageId = "old-pending",
                EventName = "x",
                Payload = "{}",
                CreatedAtUtc = old,
                Status = 0,
                NextAttemptAt = old,
            }).ExecuteAffrowsAsync(token);
        }

        var removed = await provider.GetRequiredService<MotteRetentionRunner>().RunAsync(token);
        Assert.Equal(2, removed);
        Assert.Equal(1, await CountAsync<MotteEventInboxRecord>(provider));
        Assert.Equal(1, await CountAsync<MotteEventOutboxRecord>(provider));
    }

    async Task<List<MotteEventOutboxRecord>> OutboxRowsAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<MotteEventOutboxRecord>().ToListAsync(TestContext.Current.CancellationToken);
    }

    async Task<List<MotteEventInboxRecord>> InboxRowsAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<MotteEventInboxRecord>().ToListAsync(TestContext.Current.CancellationToken);
    }

    public sealed record BoxIntegrationEvent(string Name) : IMotteIntegrationEvent;

    sealed class BoxJournal
    {
        readonly ConcurrentQueue<string> _entries = new();

        public IReadOnlyCollection<string> Entries => _entries;

        public void Add(string entry) => _entries.Enqueue(entry);
    }

    sealed class JournalBoxHandler(BoxJournal journal) : IMotteIntegrationEventHandler<BoxIntegrationEvent>
    {
        public ValueTask HandleAsync(BoxIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            journal.Add(eventData.Name);
            return ValueTask.CompletedTask;
        }
    }

    sealed class WritingBoxHandler(QuickSqlOrm orm) : IMotteIntegrationEventHandler<BoxIntegrationEvent>
    {
        public async ValueTask HandleAsync(BoxIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            await orm.Insert(new MotteEventOutboxRecord
            {
                MessageId = "business-write",
                EventName = "x",
                Payload = "{}",
                CreatedAtUtc = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(cancellationToken);
        }
    }

    sealed class WritingPoisonBoxHandler(QuickSqlOrm orm) : IMotteIntegrationEventHandler<BoxIntegrationEvent>
    {
        public async ValueTask HandleAsync(BoxIntegrationEvent eventData, CancellationToken cancellationToken)
        {
            await orm.Insert(new MotteEventOutboxRecord
            {
                MessageId = "rolled-back-write",
                EventName = "x",
                Payload = "{}",
                CreatedAtUtc = DateTime.UtcNow,
                NextAttemptAt = DateTime.UtcNow,
            }).ExecuteAffrowsAsync(cancellationToken);
            throw new InvalidOperationException("handler failed after writing");
        }
    }

    sealed class PoisonBoxHandler : IMotteIntegrationEventHandler<BoxIntegrationEvent>
    {
        public ValueTask HandleAsync(BoxIntegrationEvent eventData, CancellationToken cancellationToken)
            => throw new InvalidOperationException("always fails");
    }

    sealed class RecordingTransport : IMotteEventTransport
    {
        readonly ConcurrentQueue<MotteEventEnvelope> _published = new();
        int _attempts;

        public bool ThrowOnPublish { get; set; }

        public Task? HoldPublish { get; set; }

        public TaskCompletionSource PublishStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyCollection<MotteEventEnvelope> Published => _published;

        public int PublishAttempts => Volatile.Read(ref _attempts);

        public async ValueTask PublishAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _attempts);
            if (ThrowOnPublish)
            {
                throw new InvalidOperationException("broker unavailable");
            }

            PublishStarted.TrySetResult();
            if (HoldPublish is { } hold)
            {
                await hold.WaitAsync(cancellationToken);
            }

            _published.Enqueue(envelope);
        }

        public ValueTask PublishManyAsync(IReadOnlyList<MotteEventEnvelope> envelopes, CancellationToken cancellationToken = default)
        {
            return PublishManyCoreAsync(envelopes, cancellationToken);
        }

        async ValueTask PublishManyCoreAsync(IReadOnlyList<MotteEventEnvelope> envelopes, CancellationToken cancellationToken)
        {
            foreach (var envelope in envelopes)
            {
                await PublishAsync(envelope, cancellationToken);
            }
        }
    }

    [DependsOn(typeof(MotteEventBusQuickSqlModule), typeof(MotteQuickSqlModule))]
    sealed class EventBoxHostModule : MotteModule;
}
