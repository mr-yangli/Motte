using Microsoft.Extensions.DependencyInjection;

namespace Motte.DependencyInjection;

/// <summary>
/// Wraps a scoped <see cref="IServiceProvider"/> and caches every resolved service for the lifetime of this
/// provider instance, so repeated lazy lookups return the same instance.
/// </summary>
public interface IMotteLazyServiceProvider : IKeyedServiceProvider
{
    /// <summary>Resolves a required service, caching the result for this provider instance.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <returns>The resolved service.</returns>
    T LazyGetRequiredService<T>()
        where T : notnull;

    /// <summary>Resolves a required service, caching the result for this provider instance.</summary>
    /// <param name="serviceType">The service type.</param>
    /// <returns>The resolved service.</returns>
    object LazyGetRequiredService(Type serviceType);

    /// <summary>Resolves an optional service, caching the result for this provider instance.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <returns>The resolved service, or <see langword="null"/> when it is not registered.</returns>
    T? LazyGetService<T>();

    /// <summary>Resolves an optional service, caching the result for this provider instance.</summary>
    /// <param name="serviceType">The service type.</param>
    /// <returns>The resolved service, or <see langword="null"/> when it is not registered.</returns>
    object? LazyGetService(Type serviceType);

    /// <summary>Resolves a service, returning <paramref name="defaultValue"/> when it is not registered.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <param name="defaultValue">The value to return when the service is not registered.</param>
    /// <returns>The resolved service or <paramref name="defaultValue"/>.</returns>
    T LazyGetService<T>(T defaultValue);

    /// <summary>Resolves a service, returning <paramref name="defaultValue"/> when it is not registered.</summary>
    /// <param name="serviceType">The service type.</param>
    /// <param name="defaultValue">The value to return when the service is not registered.</param>
    /// <returns>The resolved service or <paramref name="defaultValue"/>.</returns>
    object LazyGetService(Type serviceType, object defaultValue);

    /// <summary>Builds a service through <paramref name="factory"/> once and caches the result.</summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <param name="factory">The factory that creates the service from the underlying provider.</param>
    /// <returns>The created service.</returns>
    T LazyGetService<T>(Func<IServiceProvider, object> factory);

    /// <summary>Builds a service through <paramref name="factory"/> once and caches the result.</summary>
    /// <param name="serviceType">The service type.</param>
    /// <param name="factory">The factory that creates the service from the underlying provider.</param>
    /// <returns>The created service.</returns>
    object LazyGetService(Type serviceType, Func<IServiceProvider, object> factory);
}
