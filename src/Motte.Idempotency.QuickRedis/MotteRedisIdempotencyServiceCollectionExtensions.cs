using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Motte.Health;
using Motte.Uow;
using QuickRedis;

namespace Motte.Idempotency.QuickRedis;

/// <summary>Registration helpers for the QuickRedis backed idempotency store.</summary>
public static class MotteRedisIdempotencyServiceCollectionExtensions
{
    // Kept in sync with Motte.Caching.QuickRedis and Motte.DistributedLocking.QuickRedis: all three
    // providers register the shared standalone client and must reject a second, different configured
    // connection string instead of silently reusing the first.
    const string RedisConnectionRegistrationKey = "Motte:QuickRedis:ConnectionStringRegistration";

    /// <summary>
    /// Uses an existing <see cref="IRedisClient"/> as the idempotency store. Creation stays owned by
    /// whoever built the client; this only points the store at it.
    /// </summary>
    public static IServiceCollection AddMotteRedisIdempotency(this IServiceCollection services, IRedisClient redis)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(redis);

        return Register(services, provider => redis);
    }

    /// <summary>
    /// Owns a standalone client for the idempotency store. It is registered through a factory so the
    /// container disposes its connection pool when the host stops, and an <see cref="IRedisClient"/> the
    /// host already registered keeps priority.
    /// </summary>
    public static IServiceCollection AddMotteRedisIdempotency(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        AddStandaloneRedisClient(services, connectionString);
        return Register(services, static provider => provider.GetRequiredService<IRedisClient>());
    }

    static IServiceCollection Register(IServiceCollection services, Func<IServiceProvider, IRedisClient> client)
    {
        services.AddOptions<MotteRedisIdempotencyOptions>();
        services.TryAddSingleton(TimeProvider.System);
        // Scoped because the store can defer completion to the ambient request/job unit of work, which is
        // itself scoped; a singleton would capture the root scope's manager (or fail scope validation).
        services.Replace(ServiceDescriptor.Scoped<IMotteIdempotencyStore>(provider => new MotteQuickRedisIdempotencyStore(
            client(provider),
            provider.GetRequiredService<IOptions<MotteRedisIdempotencyOptions>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IMotteUnitOfWorkManager>())));

        // The readiness probe joins exactly where the dependency is created: a host that references this
        // package without configuring Redis must not end up with a probe it cannot construct. It injects the
        // scoped store, so it shares the store's lifetime.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IMotteDependencyProbe, MotteRedisIdempotencyProbe>());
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
