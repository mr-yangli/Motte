using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Motte.Health;
using QuickRedis;

namespace Motte.DistributedLocking.QuickRedis;

/// <summary>Registration helpers for the QuickRedis backed distributed lock.</summary>
public static class MotteRedisDistributedLockingServiceCollectionExtensions
{
    // Kept in sync with Motte.Caching.QuickRedis and Motte.Idempotency.QuickRedis: all three providers
    // register the shared standalone client and must reject a second, different configured connection
    // string instead of silently reusing the first.
    const string RedisConnectionRegistrationKey = "Motte:QuickRedis:ConnectionStringRegistration";

    /// <summary>
    /// Uses an existing <see cref="IRedisClient"/> for <see cref="IMotteDistributedLock"/>. Creation stays
    /// owned by whoever built the client; this only points the lock at it.
    /// </summary>
    public static IServiceCollection AddMotteRedisDistributedLocking(this IServiceCollection services, IRedisClient redis)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(redis);

        return Register(services, provider => redis);
    }

    /// <summary>
    /// Owns a standalone client for <see cref="IMotteDistributedLock"/>. It is registered through a factory
    /// so the container disposes its connection pool when the host stops, and an <see cref="IRedisClient"/>
    /// the host already registered keeps priority.
    /// </summary>
    public static IServiceCollection AddMotteRedisDistributedLocking(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        AddStandaloneRedisClient(services, connectionString);
        return Register(services, static provider => provider.GetRequiredService<IRedisClient>());
    }

    static IServiceCollection Register(IServiceCollection services, Func<IServiceProvider, IRedisClient> client)
    {
        services.AddOptions<MotteRedisDistributedLockingOptions>();
        services.Replace(ServiceDescriptor.Singleton<IMotteDistributedLock>(provider => new QuickRedisMotteDistributedLock(
            client(provider),
            provider.GetRequiredService<IOptions<MotteRedisDistributedLockingOptions>>())));

        // The readiness probe joins exactly where the dependency is created: a host that references this
        // package without configuring Redis must not end up with a probe it cannot construct.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IMotteDependencyProbe, MotteRedisDistributedLockingProbe>());
        return services;
    }

    static void AddStandaloneRedisClient(IServiceCollection services, string connectionString)
    {
        var marker = services.LastOrDefault(static descriptor =>
            descriptor.IsKeyedService
            && descriptor.ServiceKey is string key
            && string.Equals(key, RedisConnectionRegistrationKey, StringComparison.Ordinal));
        if (marker?.KeyedImplementationInstance is Tuple<string, ServiceDescriptor> registration)
        {
            var active = services.LastOrDefault(static descriptor =>
                !descriptor.IsKeyedService && descriptor.ServiceType == typeof(IRedisClient));
            if (ReferenceEquals(active, registration.Item2))
            {
                if (!string.Equals(registration.Item1, connectionString, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Conflicting Redis connection strings were configured for the shared IRedisClient. " +
                        "Use the same connection string for caching, idempotency and distributed locking, or register IRedisClient explicitly.");
                }

                return;
            }
        }

        if (services.Any(static descriptor =>
                !descriptor.IsKeyedService && descriptor.ServiceType == typeof(IRedisClient)))
        {
            // An explicit host registration owns the client; configured strings do not replace it.
            return;
        }

        var client = ServiceDescriptor.Singleton<IRedisClient>(_ => QuickRedisClient.Standalone(connectionString));
        services.Add(client);
        services.AddKeyedSingleton(RedisConnectionRegistrationKey, Tuple.Create(connectionString, client));
    }
}
