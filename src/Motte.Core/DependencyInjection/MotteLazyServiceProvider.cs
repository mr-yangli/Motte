using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace Motte.DependencyInjection;

/// <summary>
/// Caches each service resolved through it for the lifetime of this provider instance.
/// </summary>
/// <remarks>
/// The cache key is the service type and optional key; the first resolution wins for the lifetime of the
/// instance. Register it as transient so every service that property-injects it receives its own cache over
/// the same scope's <see cref="IServiceProvider"/>.
/// </remarks>
/// <param name="serviceProvider">The scoped service provider to resolve from.</param>
public sealed class MotteLazyServiceProvider(IServiceProvider serviceProvider) : IMotteLazyServiceProvider
{
    readonly ConcurrentDictionary<(Type ServiceType, object? ServiceKey), Lazy<object?>> _services = new();

    /// <inheritdoc />
    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return GetCached((serviceType, null), () => serviceProvider.GetService(serviceType));
    }

    /// <inheritdoc />
    public object? GetKeyedService(Type serviceType, object? serviceKey)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return GetCached(
            (serviceType, serviceKey),
            () => serviceProvider.GetKeyedService(serviceType, serviceKey));
    }

    /// <inheritdoc />
    public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return GetKeyedService(serviceType, serviceKey)
            ?? throw new InvalidOperationException(
                $"No keyed service for type '{serviceType}' with key '{serviceKey}' has been registered.");
    }

    /// <inheritdoc />
    public T LazyGetRequiredService<T>()
        where T : notnull => (T)LazyGetRequiredService(typeof(T));

    /// <inheritdoc />
    public object LazyGetRequiredService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return GetService(serviceType)
            ?? throw new InvalidOperationException($"No service for type '{serviceType}' has been registered.");
    }

    /// <inheritdoc />
    public T? LazyGetService<T>() => (T?)LazyGetService(typeof(T));

    /// <inheritdoc />
    public object? LazyGetService(Type serviceType) => GetService(serviceType);

    /// <inheritdoc />
    public T LazyGetService<T>(T defaultValue) => (T)LazyGetService(typeof(T), defaultValue!);

    /// <inheritdoc />
    public object LazyGetService(Type serviceType, object defaultValue) =>
        LazyGetService(serviceType) ?? defaultValue;

    /// <inheritdoc />
    public T LazyGetService<T>(Func<IServiceProvider, object> factory) =>
        (T)LazyGetService(typeof(T), factory);

    /// <inheritdoc />
    public object LazyGetService(Type serviceType, Func<IServiceProvider, object> factory)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(factory);
        return GetCached((serviceType, null), () => factory(serviceProvider))!;
    }

    object? GetCached(
        (Type ServiceType, object? ServiceKey) key,
        Func<object?> factory)
    {
        if (key.ServiceType == typeof(IServiceProvider) && key.ServiceKey is null)
        {
            return serviceProvider;
        }

        return _services.GetOrAdd(key, _ => new Lazy<object?>(factory)).Value;
    }
}
