using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Motte.Caching;
using Motte.Caching.QuickRedis;
using Motte.Idempotency;
using Motte.Idempotency.QuickRedis;
using Motte.Modularity;
using QuickRedis;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the shared QuickRedis client registration: cache and idempotency may share one client only when
/// they ask for the same server, and a host-registered client keeps priority.
/// </summary>
public sealed class MotteRedisConfigurationTests
{
    const string First = "127.0.0.1:6379,defaultDatabase=13";
    const string Second = "127.0.0.1:6380,defaultDatabase=13";

    [Fact]
    public void ConnectionStringOverloads_RejectConflictingConnectionStrings()
    {
        var services = new ServiceCollection();
        services.AddMotteRedisCache(First);

        var failure = Assert.Throws<InvalidOperationException>(
            () => services.AddMotteRedisIdempotency(Second));

        Assert.Contains("Conflicting Redis connection strings", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectionStringOverloads_RejectConflictingConnectionStringsInEitherOrder()
    {
        var services = new ServiceCollection();
        services.AddMotteRedisIdempotency(First);

        var failure = Assert.Throws<InvalidOperationException>(
            () => services.AddMotteRedisCache(Second));

        Assert.Contains("Conflicting Redis connection strings", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectionStringOverloads_ShareTheClientWhenTheConnectionStringsMatch()
    {
        var services = new ServiceCollection();
        services.AddMotteRedisCache(First);
        services.AddMotteRedisIdempotency(First);

        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IRedisClient));
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var shared = provider.GetRequiredService<IRedisClient>();

        Assert.Same(shared, first.ServiceProvider.GetRequiredService<IRedisClient>());
        Assert.NotNull(first.ServiceProvider.GetRequiredService<IMotteCache>());
        Assert.NotNull(second.ServiceProvider.GetRequiredService<IMotteIdempotencyStore>());
        Assert.Same(shared, second.ServiceProvider.GetRequiredService<IRedisClient>());
    }

    [Fact]
    public async Task ExplicitHostClient_KeepsPriorityOverConfiguredConnectionStrings()
    {
        await using var explicitClient = QuickRedisClient.Standalone(First);
        var services = new ServiceCollection();
        services.AddSingleton<IRedisClient>(explicitClient);
        services.AddMotteRedisCache(Second);
        services.AddMotteRedisIdempotency("127.0.0.1:6381,defaultDatabase=13");

        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IRedisClient));
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        Assert.Same(explicitClient, scope.ServiceProvider.GetRequiredService<IRedisClient>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IMotteCache>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IMotteIdempotencyStore>());
    }

    [Fact]
    public async Task ExplicitHostClientRegisteredLater_KeepsPriorityOverConfiguredConnectionStrings()
    {
        var services = new ServiceCollection();
        services.AddMotteRedisCache(First);
        await using var explicitClient = QuickRedisClient.Standalone(Second);
        services.AddSingleton<IRedisClient>(explicitClient);
        services.AddMotteRedisIdempotency("127.0.0.1:6381,defaultDatabase=13");

        var active = services.Last(static descriptor =>
            !descriptor.IsKeyedService && descriptor.ServiceType == typeof(IRedisClient));
        Assert.Same(explicitClient, active.ImplementationInstance);
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        Assert.Same(explicitClient, scope.ServiceProvider.GetRequiredService<IRedisClient>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IMotteCache>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IMotteIdempotencyStore>());
    }

    [Fact]
    public async Task ConfiguredModules_ShareTheClientWhenConnectionStringsMatch()
    {
        var configuration = CreateConfiguration(First, First);
        var services = new ServiceCollection();
        services.AddMotteApplication<RedisConfigurationHostModule>(configuration);

        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IRedisClient));
        await using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IMotteCache>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IMotteIdempotencyStore>());
    }

    [Fact]
    public void ConfiguredModules_RejectConflictingConnectionStrings()
    {
        var configuration = CreateConfiguration(First, Second);
        var services = new ServiceCollection();

        var failure = Assert.Throws<MotteModuleException>(
            () => services.AddMotteApplication<RedisConfigurationHostModule>(configuration));

        var cause = Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.Contains("Conflicting Redis connection strings", cause.Message, StringComparison.Ordinal);
    }

    static IConfiguration CreateConfiguration(string cacheConnectionString, string idempotencyConnectionString)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:Caching:Redis:ConnectionString"] = cacheConnectionString,
                ["Motte:Idempotency:Redis:ConnectionString"] = idempotencyConnectionString,
            })
            .Build();

    [DependsOn(typeof(MotteCachingQuickRedisModule), typeof(MotteIdempotencyQuickRedisModule))]
    sealed class RedisConfigurationHostModule : MotteModule;
}
