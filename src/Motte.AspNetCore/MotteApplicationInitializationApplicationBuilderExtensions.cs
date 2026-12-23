using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Motte.Modularity;

namespace Motte.AspNetCore;

/// <summary>Starts the Motte module lifecycle while the HTTP pipeline can still be configured.</summary>
/// <remarks>
/// <para>
/// Call this after <see cref="MottePipelineApplicationBuilderExtensions.UseMottePipeline"/> and before starting
/// the host. Running initialization here is what lets a module's
/// <see cref="MotteModule.OnApplicationInitializationAsync"/> reach the application builder and endpoint route
/// builder through <see cref="MotteApplicationContextExtensions"/> and add middleware or map endpoints.
/// </para>
/// <para>
/// Without this call the hosted service still initializes modules at host start, as a non-web host relies on,
/// but the pipeline is already composed by then and no application builder is exposed to modules.
/// <see cref="MotteApplicationHostedService"/> sees the completed initialization and does not run modules a
/// second time.
/// </para>
/// </remarks>
public static class MotteApplicationInitializationApplicationBuilderExtensions
{
    /// <summary>Exposes the host's builders to module initialization and runs the three module initialization phases.</summary>
    /// <param name="application">The host's application builder.</param>
    /// <param name="cancellationToken">Cancelled when the host is stopping.</param>
    /// <returns>The same application builder.</returns>
    /// <exception cref="InvalidOperationException">
    /// The module graph does not include <see cref="MotteAspNetCoreModule"/>, so nothing can hold the builders.
    /// </exception>
    public static async Task<IApplicationBuilder> InitializeMotteApplicationAsync(
        this IApplicationBuilder application,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);

        var services = application.ApplicationServices;
        var accessors = services.GetService<MotteApplicationAccessors>()
            ?? throw new InvalidOperationException(
                "InitializeMotteApplicationAsync requires Motte.AspNetCore in the module graph; add " +
                "[DependsOn(typeof(MotteAspNetCoreModule))] to the root module.");

        accessors.Application = application;
        accessors.WebApplication = application as WebApplication;
        accessors.Host = application as IHost;
        accessors.EndpointRouteBuilder = application as IEndpointRouteBuilder;

        await services.GetRequiredService<MotteApplication>().InitializeAsync(cancellationToken);
        return application;
    }
}
