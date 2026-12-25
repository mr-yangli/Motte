using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Motte.DistributedLocking;
using Motte.DistributedLocking.QuickRedis;
using Motte.Health;
using Motte.Modularity;
using QuickRedis;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Offline coverage for the distributed lock contract: option validation, registration failures and the
/// health probe. Mutual exclusion itself is proved against a real Redis in MotteRedisDistributedLockingTests.
/// </summary>
public sealed class MotteDistributedLockingTests
{
    const string UnusedServer = "127.0.0.1:6379,defaultDatabase=13";

    [Fact]
    public async Task Module_InitializationFailsWithoutAConfiguredConnectionStringOrExplicitLock()
    {
        var services = new ServiceCollection();
        services.AddMotteApplication<DistributedLockingHostModule>();
        await using var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            Assert.DoesNotContain(
                scope.ServiceProvider.GetServices<IMotteDependencyProbe>(),
                static probe => probe.Name == "distributed-lock");
        }

        var application = provider.GetRequiredService<MotteApplication>();

        var failure = await Assert.ThrowsAsync<MotteModuleException>(
            async () => await application.InitializeAsync(TestContext.Current.CancellationToken));
        var cause = Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.Contains("Motte:DistributedLocking:Redis", cause.Message, StringComparison.Ordinal);
        Assert.Contains("AddMotteRedisDistributedLocking", cause.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Module_BindsProviderOptionsAndWiresStandaloneClientFromConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:DistributedLocking:Redis:ConnectionString"] = UnusedServer,
                ["Motte:DistributedLocking:Redis:KeyPrefix"] = "motte:test:lock:config:",
                ["Motte:DistributedLocking:Redis:LeaseDuration"] = "00:00:10",
                ["Motte:DistributedLocking:Redis:RenewInterval"] = "00:00:02",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddMotteApplication<DistributedLockingHostModule>(configuration);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var application = provider.GetRequiredService<MotteApplication>();

        await application.InitializeAsync(TestContext.Current.CancellationToken);
        try
        {
            using var scope = provider.CreateScope();
            Assert.IsType<QuickRedisMotteDistributedLock>(scope.ServiceProvider.GetRequiredService<IMotteDistributedLock>());
            var options = scope.ServiceProvider.GetRequiredService<IOptions<MotteRedisDistributedLockingOptions>>().Value;
            Assert.Equal("motte:test:lock:config:", options.KeyPrefix);
            Assert.Equal(TimeSpan.FromSeconds(10), options.LeaseDuration);
            Assert.Equal(TimeSpan.FromSeconds(2), options.RenewInterval);
        }
        finally
        {
            await application.ShutdownAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Module_InitializationAcceptsAnExplicitLockRegisteredAfterAddMotteApplication()
    {
        var services = new ServiceCollection();
        services.AddMotteApplication<DistributedLockingHostModule>();
        services.AddMotteRedisDistributedLocking(UnusedServer);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var application = provider.GetRequiredService<MotteApplication>();

        await application.InitializeAsync(TestContext.Current.CancellationToken);
        try
        {
            using var scope = provider.CreateScope();
            Assert.IsType<QuickRedisMotteDistributedLock>(scope.ServiceProvider.GetRequiredService<IMotteDistributedLock>());
            var probe = scope.ServiceProvider.GetServices<IMotteDependencyProbe>()
                .Single(static item => item.Name == "distributed-lock");
            Assert.IsType<MotteRedisDistributedLockingProbe>(probe);
        }
        finally
        {
            await application.ShutdownAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Options_RejectImpossibleLeaseAndRenewalBounds()
    {
        await using var redis = QuickRedisClient.Standalone(UnusedServer);

        Assert.Throws<ArgumentOutOfRangeException>(() => Create(redis, new MotteRedisDistributedLockingOptions
        {
            LeaseDuration = TimeSpan.FromMilliseconds(500),
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(redis, new MotteRedisDistributedLockingOptions
        {
            LeaseDuration = TimeSpan.FromHours(25),
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(redis, new MotteRedisDistributedLockingOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(1),
            RenewInterval = TimeSpan.FromSeconds(1),
        }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(redis, new MotteRedisDistributedLockingOptions
        {
            RenewInterval = TimeSpan.FromMilliseconds(50),
        }));

        // Disabling renewal is a valid choice; only the lease bound remains.
        Assert.NotNull(Create(redis, new MotteRedisDistributedLockingOptions
        {
            LeaseDuration = TimeSpan.FromSeconds(1),
            RenewInterval = null,
        }));
    }

    [Fact]
    public async Task Provider_RejectsBlankNamesAndNegativeWaitTimeoutsBeforeTouchingRedis()
    {
        await using var redis = QuickRedisClient.Standalone(UnusedServer);
        var distributedLock = Create(redis, new MotteRedisDistributedLockingOptions { KeyPrefix = "motte:test:lock:" });

        await Assert.ThrowsAsync<ArgumentException>(
            async () => await distributedLock.TryAcquireAsync("  "));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            async () => await distributedLock.TryAcquireAsync("orders:1", TimeSpan.FromMilliseconds(-5)));
    }

    [Fact]
    public void KeyPrefix_FallsBackToTheEntryAssemblyAndKeepsAnExplicitPrefix()
    {
        var expected = "motte:" + (Assembly.GetEntryAssembly()?.GetName().Name ?? "app") + ":lock:";

        Assert.Equal(expected, new MotteRedisDistributedLockingOptions().ResolveKeyPrefix());
        Assert.Equal(
            "shop:locks:",
            new MotteRedisDistributedLockingOptions { KeyPrefix = "shop:locks:" }.ResolveKeyPrefix());
    }

    [Fact]
    public async Task AddMotteRedisDistributedLocking_RegistersSingletonAndReadinessProbe()
    {
        var services = new ServiceCollection();
        services.AddMotteRedisDistributedLocking(UnusedServer);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        var first = scope.ServiceProvider.GetRequiredService<IMotteDistributedLock>();
        var second = scope.ServiceProvider.GetRequiredService<IMotteDistributedLock>();
        Assert.Same(first, second);
        Assert.IsType<QuickRedisMotteDistributedLock>(first);

        var probe = scope.ServiceProvider.GetServices<IMotteDependencyProbe>()
            .Single(static item => item.Name == "distributed-lock");
        Assert.IsType<MotteRedisDistributedLockingProbe>(probe);
    }

    [Fact]
    public async Task Probe_SucceedsForNonRedisProvidersAndReportsFailureWithoutTheUnderlyingMessage()
    {
        var opaque = await new MotteRedisDistributedLockingProbe(new OpaqueLock()).CheckAsync(CancellationToken.None);
        Assert.True(opaque.IsSuccess);

        var thrown = await new MotteRedisDistributedLockingProbe(new UnhealthyLock(throws: true)).CheckAsync(CancellationToken.None);
        Assert.True(thrown.IsFailure);
        Assert.Equal("Health.DistributedLockingUnavailable", thrown.Error.Code);
        Assert.DoesNotContain("secret-host", thrown.Error.Message, StringComparison.Ordinal);

        var unanswered = await new MotteRedisDistributedLockingProbe(new UnhealthyLock(throws: false)).CheckAsync(CancellationToken.None);
        Assert.True(unanswered.IsFailure);
        Assert.Equal("Health.DistributedLockingUnavailable", unanswered.Error.Code);
    }

    [Fact]
    public async Task Probe_ReportsAnUnreachableEndpointWithoutLeakingItsAddress()
    {
        // Port 1 refuses immediately; bounded timeouts keep a firewall-drop environment from stalling the book.
        await using var unreachable = QuickRedisClient.Standalone("127.0.0.1:1,connectTimeout=300,receiveTimeout=300");
        var distributedLock = Create(unreachable, new MotteRedisDistributedLockingOptions
        {
            KeyPrefix = "motte:test:lock:probe:",
        });
        var probe = new MotteRedisDistributedLockingProbe(distributedLock);

        var result = await probe.CheckAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.IsFailure);
        Assert.Equal("Health.DistributedLockingUnavailable", result.Error.Code);
        Assert.DoesNotContain("127.0.0.1", result.Error.Message, StringComparison.Ordinal);
    }

    static QuickRedisMotteDistributedLock Create(IRedisClient redis, MotteRedisDistributedLockingOptions options)
        => new(redis, new OptionsWrapper<MotteRedisDistributedLockingOptions>(options));

    [DependsOn(typeof(MotteDistributedLockingQuickRedisModule))]
    sealed class DistributedLockingHostModule : MotteModule;

    sealed class OpaqueLock : IMotteDistributedLock
    {
        public ValueTask<IMotteDistributedLockHandle?> TryAcquireAsync(
            string name,
            TimeSpan timeout = default,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IMotteDistributedLockHandle?>(null);
    }

    sealed class UnhealthyLock(bool throws) : IMotteDistributedLock, IMotteRedisDistributedLockingHealth
    {
        public ValueTask<IMotteDistributedLockHandle?> TryAcquireAsync(
            string name,
            TimeSpan timeout = default,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IMotteDistributedLockHandle?>(null);

        public ValueTask<bool> PingAsync(CancellationToken cancellationToken)
            => throws
                ? throw new InvalidOperationException("connect to secret-host:6432 timed out")
                : ValueTask.FromResult(false);
    }
}
