using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Motte.AspNetCore;
using Motte.AspNetCore.HttpApi;
using Motte.AspNetCore.Idempotency;
using Motte.Health;
using Motte.Idempotency;
using Motte.Idempotency.QuickRedis;
using Motte.Modularity;
using Motte.QuickSql;
using Motte.Uow;
using QuickRedis;
using QuickSql;
using QuickSql.Schema;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Exercises the QuickRedis idempotency store and the HTTP middleware over it against a real Redis target,
/// because the point of this provider is cross-node replay with atomic acquisition — something a stub
/// cannot show.
/// </summary>
public sealed class MotteRedisIdempotencyTests
{
    [Fact]
    public async Task TryAcquire_ReplaysCompletedResponseAndConflictsOnADifferentRequest()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var (redis, store, prefix) = CreateStore();
        await using var _ = redis;
        try
        {
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);
            var fingerprint = Fingerprint("first");
            var acquired = await store.TryAcquireAsync("tenant:1", "create", "key-1", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, acquired.Status);
            Assert.False(string.IsNullOrWhiteSpace(acquired.LeaseId));

            var held = await store.TryAcquireAsync("tenant:1", "create", "key-1", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.InProgress, held.Status);
            Assert.NotNull(held.RetryAfter);
            Assert.InRange(held.RetryAfter!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30));

            var body = new byte[] { 1, 0, 2, 255 };
            await store.CompleteAsync(
                "tenant:1",
                "create",
                "key-1",
                acquired.LeaseId!,
                new MotteIdempotencyResponse(
                    201,
                    "application/json",
                    body,
                    new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) { ["ETag"] = ["v1"] }),
                expires,
                default);

            var replay = await store.TryAcquireAsync("tenant:1", "create", "key-1", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Replay, replay.Status);
            Assert.Equal(201, replay.Response!.StatusCode);
            Assert.Equal("application/json", replay.Response.ContentType);
            Assert.Equal(["v1"], replay.Response.Headers["ETag"]);
            Assert.Equal(body, replay.Response.Body.ToArray());

            var conflict = await store.TryAcquireAsync(
                "tenant:1", "create", "key-1", Fingerprint("other"), expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Conflict, conflict.Status);

            var otherOperation = await store.TryAcquireAsync(
                "tenant:1", "update", "key-1", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, otherOperation.Status);
        }
        finally
        {
            await DeletePrefixAsync(redis, prefix);
        }
    }

    [Fact]
    public async Task Complete_RoundTripsABodylessResponse()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var (redis, store, prefix) = CreateStore();
        await using var _ = redis;
        try
        {
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);
            var fingerprint = Fingerprint("no-content");
            var acquired = await store.TryAcquireAsync("tenant:1", "delete", "key-204", fingerprint, expires, default);
            await store.CompleteAsync(
                "tenant:1",
                "delete",
                "key-204",
                acquired.LeaseId!,
                new MotteIdempotencyResponse(204, null, ReadOnlyMemory<byte>.Empty, new Dictionary<string, string[]>()),
                expires,
                default);

            var replay = await store.TryAcquireAsync("tenant:1", "delete", "key-204", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Replay, replay.Status);
            Assert.Equal(204, replay.Response!.StatusCode);
            Assert.Null(replay.Response.ContentType);
            Assert.Empty(replay.Response.Body.ToArray());
        }
        finally
        {
            await DeletePrefixAsync(redis, prefix);
        }
    }

    [Fact]
    public async Task Release_OnlyFreesTheMatchingInProgressClaim()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var (redis, store, prefix) = CreateStore();
        await using var _ = redis;
        try
        {
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);
            var fingerprint = Fingerprint("released");
            var acquired = await store.TryAcquireAsync("tenant:1", "create", "key-7", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, acquired.Status);

            // A lease that never owned the key must not free it.
            await store.ReleaseAsync("tenant:1", "create", "key-7", "not-the-lease", default);
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.InProgress,
                (await store.TryAcquireAsync("tenant:1", "create", "key-7", fingerprint, expires, default)).Status);

            await store.ReleaseAsync("tenant:1", "create", "key-7", acquired.LeaseId!, default);
            var retried = await store.TryAcquireAsync("tenant:1", "create", "key-7", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, retried.Status);

            // A stale release must not disturb the claim that is now current.
            await store.ReleaseAsync("tenant:1", "create", "key-7", acquired.LeaseId!, default);
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.InProgress,
                (await store.TryAcquireAsync("tenant:1", "create", "key-7", fingerprint, expires, default)).Status);

            await store.CompleteAsync(
                "tenant:1",
                "create",
                "key-7",
                retried.LeaseId!,
                new MotteIdempotencyResponse(200, "text/plain", Encoding.UTF8.GetBytes("ok"), new Dictionary<string, string[]>()),
                expires,
                default);

            // Releasing a completed key is a no-op: its response stays replayable.
            await store.ReleaseAsync("tenant:1", "create", "key-7", retried.LeaseId!, default);
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.Replay,
                (await store.TryAcquireAsync("tenant:1", "create", "key-7", fingerprint, expires, default)).Status);
        }
        finally
        {
            await DeletePrefixAsync(redis, prefix);
        }
    }

    [Fact]
    public async Task Complete_RejectsAStaleLeaseAndKeepsTheRunningClaim()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var (redis, store, prefix) = CreateStore();
        await using var _ = redis;
        try
        {
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);
            var fingerprint = Fingerprint("stale");
            var acquired = await store.TryAcquireAsync("tenant:1", "create", "key-8", fingerprint, expires, default);
            var response = new MotteIdempotencyResponse(
                200, "text/plain", Encoding.UTF8.GetBytes("body"), new Dictionary<string, string[]>());

            await Assert.ThrowsAsync<MotteIdempotencyStoreUnavailableException>(async () =>
                await store.CompleteAsync("tenant:1", "create", "key-8", "stale-lease", response, expires, default));
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.InProgress,
                (await store.TryAcquireAsync("tenant:1", "create", "key-8", fingerprint, expires, default)).Status);

            await store.CompleteAsync("tenant:1", "create", "key-8", acquired.LeaseId!, response, expires, default);
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.Replay,
                (await store.TryAcquireAsync("tenant:1", "create", "key-8", fingerprint, expires, default)).Status);
        }
        finally
        {
            await DeletePrefixAsync(redis, prefix);
        }
    }

    [Fact]
    public async Task KeysAndCompletedResponsesExpireOnTheServer()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var (redis, store, prefix) = CreateStore();
        await using var _ = redis;
        try
        {
            var token = TestContext.Current.CancellationToken;
            var fingerprint = Fingerprint("expiring");
            var leaseExpires = DateTimeOffset.UtcNow.AddMilliseconds(300);
            var acquired = await store.TryAcquireAsync("tenant:1", "create", "key-lease", fingerprint, leaseExpires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, acquired.Status);

            await Task.Delay(800, token);
            var reacquired = await store.TryAcquireAsync("tenant:1", "create", "key-lease", fingerprint, leaseExpires.AddMinutes(5), default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, reacquired.Status);

            var retentionExpires = DateTimeOffset.UtcNow.AddMilliseconds(300);
            await store.CompleteAsync(
                "tenant:1",
                "create",
                "key-lease",
                reacquired.LeaseId!,
                new MotteIdempotencyResponse(200, "text/plain", Encoding.UTF8.GetBytes("body"), new Dictionary<string, string[]>()),
                retentionExpires,
                default);
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.Replay,
                (await store.TryAcquireAsync("tenant:1", "create", "key-lease", fingerprint, retentionExpires, default)).Status);

            await Task.Delay(800, token);
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.Acquired,
                (await store.TryAcquireAsync("tenant:1", "create", "key-lease", fingerprint, DateTimeOffset.UtcNow.AddMinutes(5), default)).Status);
        }
        finally
        {
            await DeletePrefixAsync(redis, prefix);
        }
    }

    [Fact]
    public async Task CompletedResponseReplaysAcrossIndependentClientsAndPrefixesIsolate()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var first = CreateStore();
        await using var firstRedis = first.Redis;
        var second = CreateStore(prefix: first.Prefix);
        await using var secondRedis = second.Redis;
        var isolated = CreateStore();
        await using var isolatedRedis = isolated.Redis;
        try
        {
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);
            var fingerprint = Fingerprint("shared");
            var acquired = await first.Store.TryAcquireAsync("tenant:1", "create", "key-shared", fingerprint, expires, default);
            await first.Store.CompleteAsync(
                "tenant:1",
                "create",
                "key-shared",
                acquired.LeaseId!,
                new MotteIdempotencyResponse(200, "text/plain", Encoding.UTF8.GetBytes("shared"), new Dictionary<string, string[]>()),
                expires,
                default);

            // Another node reading the same prefix replays; a different namespace never sees the key.
            var replay = await second.Store.TryAcquireAsync("tenant:1", "create", "key-shared", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Replay, replay.Status);
            Assert.Equal("shared", Encoding.UTF8.GetString(replay.Response!.Body.Span));

            var absent = await isolated.Store.TryAcquireAsync("tenant:1", "create", "key-shared", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, absent.Status);
        }
        finally
        {
            await DeletePrefixAsync(firstRedis, first.Prefix);
            await DeletePrefixAsync(isolatedRedis, isolated.Prefix);
        }
    }

    [Fact]
    public async Task Complete_WaitsForPostCommitWhenAUnitOfWorkIsActive()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var unitOfWork = new TestUnitOfWork();
        var (redis, store, prefix) = CreateStore(unitOfWorkManager: new TestUnitOfWorkManager(unitOfWork));
        await using var _ = redis;
        try
        {
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);
            var fingerprint = Fingerprint("deferred");
            var acquired = await store.TryAcquireAsync("tenant:1", "create", "key-9", fingerprint, expires, default);
            await store.CompleteAsync(
                "tenant:1",
                "create",
                "key-9",
                acquired.LeaseId!,
                new MotteIdempotencyResponse(200, "text/plain", Encoding.UTF8.GetBytes("body"), new Dictionary<string, string[]>()),
                expires,
                default);

            // Nothing is replayable until the boundary commits: a rollback must leave no answer behind.
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.InProgress,
                (await store.TryAcquireAsync("tenant:1", "create", "key-9", fingerprint, expires, default)).Status);

            await unitOfWork.RunPostCommitAsync();
            var replay = await store.TryAcquireAsync("tenant:1", "create", "key-9", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Replay, replay.Status);
            Assert.Equal("body", Encoding.UTF8.GetString(replay.Response!.Body.Span));

            // A unit of work that already settled has no post-commit phase left to join, so it writes now.
            await unitOfWork.RollbackAsync();
            var settledAcquired = await store.TryAcquireAsync("tenant:1", "create", "key-10", fingerprint, expires, default);
            await store.CompleteAsync(
                "tenant:1",
                "create",
                "key-10",
                settledAcquired.LeaseId!,
                new MotteIdempotencyResponse(200, "text/plain", Encoding.UTF8.GetBytes("settled"), new Dictionary<string, string[]>()),
                expires,
                default);
            Assert.Equal(
                MotteIdempotencyAcquisitionStatus.Replay,
                (await store.TryAcquireAsync("tenant:1", "create", "key-10", fingerprint, expires, default)).Status);
        }
        finally
        {
            await DeletePrefixAsync(redis, prefix);
        }
    }

    [Fact]
    public async Task TryAcquire_ConflictsWhenTheRunningClaimHasADifferentFingerprint()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var (redis, store, prefix) = CreateStore();
        await using var _ = redis;
        try
        {
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);
            var fingerprint = Fingerprint("owner");
            var acquired = await store.TryAcquireAsync("tenant:1", "create", "key-running", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, acquired.Status);

            // Another payload under the same key while the original is still running is a conflict, not a
            // transient retry of the same request.
            var conflict = await store.TryAcquireAsync(
                "tenant:1", "create", "key-running", Fingerprint("other"), expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Conflict, conflict.Status);

            var held = await store.TryAcquireAsync("tenant:1", "create", "key-running", fingerprint, expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.InProgress, held.Status);

            await store.ReleaseAsync("tenant:1", "create", "key-running", acquired.LeaseId!, default);
            var retried = await store.TryAcquireAsync(
                "tenant:1", "create", "key-running", Fingerprint("other"), expires, default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, retried.Status);
        }
        finally
        {
            await DeletePrefixAsync(redis, prefix);
        }
    }

    [Fact]
    public async Task AddMotteRedisIdempotency_RegistersScopedStoreAndReadinessProbe()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var redis = RedisTarget.Connect();
        await using var _ = redis;
        var prefix = "motte:test:idempotency:di:" + Guid.NewGuid().ToString("N") + ":";
        var services = new ServiceCollection();
        services.AddMotteRedisIdempotency(redis);
        services.Configure<MotteRedisIdempotencyOptions>(options => options.KeyPrefix = prefix);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IMotteIdempotencyStore>());
        using var scope = provider.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IMotteIdempotencyStore>();
        Assert.IsType<MotteQuickRedisIdempotencyStore>(store);

        var probe = scope.ServiceProvider.GetServices<IMotteDependencyProbe>().Single(static item => item.Name == "idempotency");
        var result = await probe.CheckAsync(CancellationToken.None);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Module_BindsProviderOptionsAndWiresStandaloneClientFromConfiguration()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var prefix = "motte:test:idempotency:module:" + Guid.NewGuid().ToString("N") + ":";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:Idempotency:Redis:ConnectionString"] = RedisTarget.ConnectionString,
                ["Motte:Idempotency:Redis:KeyPrefix"] = prefix,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddMotteApplication<RedisIdempotencyHostModule>(configuration);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        var store = scope.ServiceProvider.GetRequiredService<IMotteIdempotencyStore>();
        Assert.IsType<MotteQuickRedisIdempotencyStore>(store);
        Assert.Equal(prefix, scope.ServiceProvider.GetRequiredService<IOptions<MotteRedisIdempotencyOptions>>().Value.KeyPrefix);

        await using var verify = RedisTarget.Connect();
        try
        {
            var acquired = await store.TryAcquireAsync(
                "tenant:1", "create", "module-key", Fingerprint("module"), DateTimeOffset.UtcNow.AddMinutes(1), default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, acquired.Status);
        }
        finally
        {
            await DeletePrefixAsync(verify, prefix);
        }
    }

    [Fact]
    public async Task Module_InitializationFailsWithoutAConfiguredConnectionStringOrExplicitStore()
    {
        var services = new ServiceCollection();
        services.AddMotteApplication<RedisIdempotencyHostModule>();
        await using var provider = services.BuildServiceProvider();
        var application = provider.GetRequiredService<MotteApplication>();

        var failure = await Assert.ThrowsAsync<MotteModuleException>(
            async () => await application.InitializeAsync(TestContext.Current.CancellationToken));
        var cause = Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.Contains("Motte:Idempotency:Redis", cause.Message, StringComparison.Ordinal);
        Assert.Contains("AddMotteRedisIdempotency", cause.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Module_InitializationAcceptsAnExplicitStoreRegisteredAfterAddMotteApplication()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var redis = RedisTarget.Connect();
        await using var _ = redis;
        var prefix = "motte:test:idempotency:explicit:" + Guid.NewGuid().ToString("N") + ":";
        var services = new ServiceCollection();
        services.AddMotteApplication<RedisIdempotencyHostModule>();
        services.Configure<MotteRedisIdempotencyOptions>(options => options.KeyPrefix = prefix);
        services.AddMotteRedisIdempotency(redis);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var application = provider.GetRequiredService<MotteApplication>();

        try
        {
            await application.InitializeAsync(TestContext.Current.CancellationToken);
            Assert.True(application.IsInitialized);

            using var scope = provider.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<IMotteIdempotencyStore>();
            var acquired = await store.TryAcquireAsync(
                "tenant:1", "create", "explicit-key", Fingerprint("explicit"), DateTimeOffset.UtcNow.AddMinutes(1), default);
            Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, acquired.Status);
        }
        finally
        {
            await application.ShutdownAsync(TestContext.Current.CancellationToken);
            await DeletePrefixAsync(redis, prefix);
        }
    }

    [Fact]
    public async Task ScopedStore_PersistsCompletionOnlyAfterTheRequestUnitOfWorkCommits()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var database = Path.Combine(Path.GetTempPath(), $"motte-idem-redis-{Guid.NewGuid():N}.db");
        var prefix = "motte:test:idempotency:scoped:" + Guid.NewGuid().ToString("N") + ":";
        var cleanupRedis = RedisTarget.Connect();
        await using var cleanupOwner = cleanupRedis;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development,
        });
        builder.Logging.ClearProviders();
        builder.Host.UseDefaultServiceProvider(static options => options.ValidateScopes = true);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Motte:QuickSql:DbKind"] = nameof(DbKind.Sqlite),
            ["Motte:QuickSql:ConnectionString"] = $"Data Source={database}",
            ["Motte:QuickSql:SchemaSync"] = nameof(SchemaSyncPolicy.Execute),
            ["Motte:QuickSql:ForceSchemaSync"] = "true",
            ["Motte:Idempotency:Redis:ConnectionString"] = RedisTarget.ConnectionString,
            ["Motte:Idempotency:Redis:KeyPrefix"] = prefix,
        });
        builder.Services.AddMotteApplication<RedisIdempotencyCompositionModule>(builder.Configuration);
        builder.Services.AddSingleton<IQuickSqlSchemaContributor, TestDocSchemaContributor>();
        var application = builder.Build();

        try
        {
            await MotteQuickSqlSchema.SyncStructureAsync(application.Services);
            await application.Services.GetRequiredService<MotteApplication>()
                .InitializeAsync(TestContext.Current.CancellationToken);
            var expires = DateTimeOffset.UtcNow.AddMinutes(5);

            await using (var scope = application.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                var store = services.GetRequiredService<IMotteIdempotencyStore>();
                var orm = services.GetRequiredService<QuickSqlOrm>();
                var manager = services.GetRequiredService<IMotteUnitOfWorkManager>();
                await using var context = new TestDataDbContext(orm, services);
                var fingerprint = Fingerprint("committed");
                var acquired = await store.TryAcquireAsync(
                    "tenant:1", "create", "key-committed", fingerprint, expires, default);
                Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, acquired.Status);

                await using (var unitOfWork = manager.Begin())
                {
                    unitOfWork.Enlist(context);
                    context.Docs.Add(new TestDoc { Title = "committed-row" });
                    await store.CompleteAsync(
                        "tenant:1",
                        "create",
                        "key-committed",
                        acquired.LeaseId!,
                        new MotteIdempotencyResponse(
                            200,
                            "text/plain",
                            Encoding.UTF8.GetBytes("committed-body"),
                            new Dictionary<string, string[]>()),
                        expires,
                        default);
                    await unitOfWork.CommitAsync(TestContext.Current.CancellationToken);
                }
            }

            await using (var scope = application.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                var store = services.GetRequiredService<IMotteIdempotencyStore>();
                var orm = services.GetRequiredService<QuickSqlOrm>();
                var manager = services.GetRequiredService<IMotteUnitOfWorkManager>();
                await using var context = new TestDataDbContext(orm, services);
                var fingerprint = Fingerprint("rolled-back");
                var acquired = await store.TryAcquireAsync(
                    "tenant:1", "create", "key-rolled-back", fingerprint, expires, default);
                Assert.Equal(MotteIdempotencyAcquisitionStatus.Acquired, acquired.Status);

                await using (var unitOfWork = manager.Begin())
                {
                    unitOfWork.Enlist(context);
                    context.Docs.Add(new TestDoc { Title = "rolled-back-row" });
                    await store.CompleteAsync(
                        "tenant:1",
                        "create",
                        "key-rolled-back",
                        acquired.LeaseId!,
                        new MotteIdempotencyResponse(
                            200,
                            "text/plain",
                            Encoding.UTF8.GetBytes("rolled-back-body"),
                            new Dictionary<string, string[]>()),
                        expires,
                        default);
                    await unitOfWork.RollbackAsync(TestContext.Current.CancellationToken);
                }
            }

            await using (var scope = application.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;
                var store = services.GetRequiredService<IMotteIdempotencyStore>();
                var replay = await store.TryAcquireAsync(
                    "tenant:1", "create", "key-committed", Fingerprint("committed"), expires, default);
                Assert.Equal(MotteIdempotencyAcquisitionStatus.Replay, replay.Status);
                Assert.Equal("committed-body", Encoding.UTF8.GetString(replay.Response!.Body.Span));

                var rolledBack = await store.TryAcquireAsync(
                    "tenant:1", "create", "key-rolled-back", Fingerprint("rolled-back"), expires, default);
                Assert.Equal(MotteIdempotencyAcquisitionStatus.InProgress, rolledBack.Status);

                var orm = services.GetRequiredService<QuickSqlOrm>();
                var rows = await orm.Select<TestDoc>().OrderBy(static row => row.Id).ToListAsync();
                Assert.Equal(["committed-row"], rows.Select(static row => row.Title).ToArray());
            }
        }
        finally
        {
            await application.DisposeAsync();
            SqliteConnection.ClearAllPools();
            for (var attempt = 0; attempt < 10 && File.Exists(database); attempt++)
            {
                try
                {
                    File.Delete(database);
                }
                catch (IOException)
                {
                    await Task.Delay(50);
                }
            }

            await DeletePrefixAsync(cleanupRedis, prefix);
        }
    }

    [Fact]
    public async Task Middleware_ReplaysThroughRedisWithoutReexecutingTheEndpoint()
    {
        await RedisTarget.SkipUnlessAvailableAsync();

        var prefix = "motte:test:idempotency:http:" + Guid.NewGuid().ToString("N") + ":";
        var redis = RedisTarget.Connect();
        await using var redisOwner = redis;
        var executions = 0;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddMotteApplication<RedisIdempotencyWebHostModule>();
        builder.Services.AddMotteIdempotency();
        builder.Services.AddSingleton<IMotteIdempotencyPartitionResolver, FixedPartitionResolver>();
        builder.Services.Configure<MotteRedisIdempotencyOptions>(options => options.KeyPrefix = prefix);
        builder.Services.AddMotteRedisIdempotency(redis);

        var application = builder.Build();
        application.UseRouting();
        application.UseMotteIdempotency();
        application.MapPost("/api/redis-idempotent", async context =>
        {
            executions++;
            await context.Response.WriteAsync("executed:" + executions);
        }).WithMetadata(new MotteIdempotentAttribute());
        await application.StartAsync();

        try
        {
            var address = application.Services.GetRequiredService<
                Microsoft.AspNetCore.Hosting.Server.IServer>().Features
                .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using var first = await SendIdempotentAsync(client, "redis-key", "payload");
            Assert.True(first.IsSuccessStatusCode);
            Assert.Equal("executed:1", await first.Content.ReadAsStringAsync());

            using var replay = await SendIdempotentAsync(client, "redis-key", "payload");
            Assert.True(replay.IsSuccessStatusCode);
            Assert.Equal("executed:1", await replay.Content.ReadAsStringAsync());
            Assert.Equal(1, executions);
        }
        finally
        {
            await application.StopAsync();
            await application.DisposeAsync();
            await DeletePrefixAsync(redis, prefix);
        }
    }

    static Task<HttpResponseMessage> SendIdempotentAsync(HttpClient client, string key, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/redis-idempotent")
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain")
        };
        request.Headers.Add(MotteIdempotencyOptions.HeaderName, key);
        return client.SendAsync(request);
    }

    static (IRedisClient Redis, MotteQuickRedisIdempotencyStore Store, string Prefix) CreateStore(
        TimeProvider? timeProvider = null,
        IMotteUnitOfWorkManager? unitOfWorkManager = null,
        string? prefix = null)
    {
        var redis = RedisTarget.Connect();
        var resolvedPrefix = prefix ?? "motte:test:idempotency:" + Guid.NewGuid().ToString("N") + ":";
        var options = new MotteRedisIdempotencyOptions { KeyPrefix = resolvedPrefix };
        var store = new MotteQuickRedisIdempotencyStore(
            redis,
            new OptionsWrapper<MotteRedisIdempotencyOptions>(options),
            timeProvider ?? TimeProvider.System,
            unitOfWorkManager);
        return (redis, store, resolvedPrefix);
    }

    static async Task DeletePrefixAsync(IRedisClient redis, string prefix)
    {
        var keys = await redis.ScanKeysAllAsync(prefix + "*");
        if (keys.Length > 0)
        {
            await redis.DelAsync(keys, CancellationToken.None);
        }
    }

    static byte[] Fingerprint(string body) => SHA256.HashData(Encoding.UTF8.GetBytes(body));

    [DependsOn(typeof(MotteIdempotencyQuickRedisModule))]
    sealed class RedisIdempotencyHostModule : MotteModule;

    [DependsOn(typeof(MotteQuickSqlModule), typeof(MotteIdempotencyQuickRedisModule))]
    sealed class RedisIdempotencyCompositionModule : MotteModule;

    [DependsOn(typeof(MotteIdempotencyQuickRedisModule), typeof(MotteAspNetCoreModule))]
    sealed class RedisIdempotencyWebHostModule : MotteModule;

    sealed class FixedPartitionResolver : IMotteIdempotencyPartitionResolver
    {
        public ValueTask<string> ResolvePartitionAsync(HttpContext httpContext, CancellationToken cancellationToken)
            => ValueTask.FromResult("test-partition");
    }

    sealed class TestUnitOfWorkManager(TestUnitOfWork? current) : IMotteUnitOfWorkManager
    {
        public IMotteUnitOfWork? Current => current;

        public ValueTask<IMotteUnitOfWork> BeginAsync(
            MotteUnitOfWorkOptions? options = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public IMotteUnitOfWork Begin(MotteUnitOfWorkOptions? options = null) => throw new NotSupportedException();
    }

    sealed class TestUnitOfWork : IMotteUnitOfWork
    {
        readonly List<Func<CancellationToken, ValueTask>> _postCommit = [];

        public MotteUnitOfWorkOptions Options { get; } = new();

        public bool IsCommitted { get; private set; }

        public bool IsCompleted { get; private set; }

        public void Enlist(IMotteUnitOfWorkParticipant participant)
        {
        }

        public ValueTask SaveChangesAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public async ValueTask CommitAsync(CancellationToken cancellationToken = default)
        {
            await RunPostCommitAsync(cancellationToken);
            IsCommitted = true;
            IsCompleted = true;
        }

        public ValueTask RollbackAsync(CancellationToken cancellationToken = default)
        {
            IsCompleted = true;
            return ValueTask.CompletedTask;
        }

        public void AddPreCommit(Func<CancellationToken, ValueTask> callback)
        {
        }

        public void AddPostCommit(Func<CancellationToken, ValueTask> callback) => _postCommit.Add(callback);

        public async ValueTask RunPostCommitAsync(CancellationToken cancellationToken = default)
        {
            foreach (var callback in _postCommit)
            {
                await callback(cancellationToken);
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
