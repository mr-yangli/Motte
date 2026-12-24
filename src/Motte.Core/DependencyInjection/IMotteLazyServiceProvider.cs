using Microsoft.Extensions.DependencyInjection;

namespace Motte.DependencyInjection;

/// <summary>
/// Wraps a scoped <see cref="IServiceProvider"/> and caches every resolved service for the lifetime of this
/// provider instance, so repeated lookups return the same instance.
/// </summary>
/// <remarks>
/// Use the standard <see cref="ServiceProviderServiceExtensions"/> methods
/// (<c>GetService&lt;T&gt;</c>, <c>GetRequiredService&lt;T&gt;</c>) on this provider; they route through the
/// cached <see cref="IServiceProvider.GetService(Type)"/> implementation.
/// </remarks>
public interface IMotteLazyServiceProvider : IKeyedServiceProvider;
