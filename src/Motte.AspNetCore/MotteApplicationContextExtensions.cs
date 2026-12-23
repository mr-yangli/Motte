using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Motte.Modularity;

namespace Motte.AspNetCore;

/// <summary>Host accessors for a module's application initialization hooks.</summary>
/// <remarks>
/// <para>
/// The builder accessors need the host to call
/// <see cref="MotteApplicationInitializationApplicationBuilderExtensions.InitializeMotteApplicationAsync"/>
/// before starting; with the default hosted-service initialization the pipeline is already composed and the
/// nullable variants return null. Middleware that must run at a fixed position relative to the framework's
/// steps still belongs in an <see cref="IMottePipelineContributor"/>; middleware added through the application
/// builder runs after every step <c>UseMottePipeline()</c> added, in module dependency order, and endpoints
/// mapped through <see cref="GetEndpointRouteBuilder"/> are picked up by the pipeline's routing step.
/// </para>
/// </remarks>
public static class MotteApplicationContextExtensions
{
    /// <summary>Gets the application builder, or null when the host did not initialize modules explicitly.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host's application builder, or null.</returns>
    public static IApplicationBuilder? GetApplicationBuilderOrNull(this MotteApplicationContext context)
        => Accessors(context)?.Application;

    /// <summary>Gets the application builder so initialization can add middleware or endpoint conventions.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host's application builder.</returns>
    /// <exception cref="InvalidOperationException">
    /// The host did not call <c>InitializeMotteApplicationAsync</c> before starting.
    /// </exception>
    public static IApplicationBuilder GetApplicationBuilder(this MotteApplicationContext context)
        => GetApplicationBuilderOrNull(context) ?? throw Missing("application builder");

    /// <summary>Gets the web application, or null when the host did not initialize modules through one explicitly.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host's web application, or null.</returns>
    public static WebApplication? GetWebApplicationOrNull(this MotteApplicationContext context)
        => Accessors(context)?.WebApplication;

    /// <summary>Gets the web application for initialization that needs the full host object rather than the builder interface.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host's web application.</returns>
    /// <exception cref="InvalidOperationException">
    /// The host did not call <c>InitializeMotteApplicationAsync</c> with a <see cref="WebApplication"/>.
    /// </exception>
    public static WebApplication GetWebApplication(this MotteApplicationContext context)
        => GetWebApplicationOrNull(context) ?? throw Missing("web application");

    /// <summary>Gets the endpoint route builder, or null when the host did not initialize modules explicitly.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host's endpoint route builder, or null.</returns>
    public static IEndpointRouteBuilder? GetEndpointRouteBuilderOrNull(this MotteApplicationContext context)
        => Accessors(context)?.EndpointRouteBuilder;

    /// <summary>Gets the endpoint route builder so initialization can map endpoints for its module.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host's endpoint route builder.</returns>
    /// <exception cref="InvalidOperationException">
    /// The host did not call <c>InitializeMotteApplicationAsync</c> before starting, or its application builder
    /// is not an <see cref="IEndpointRouteBuilder"/>.
    /// </exception>
    public static IEndpointRouteBuilder GetEndpointRouteBuilder(this MotteApplicationContext context)
        => GetEndpointRouteBuilderOrNull(context) ?? throw Missing("endpoint route builder");

    /// <summary>Gets the host, or null when the host did not initialize modules explicitly through one.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host object, or null.</returns>
    public static IHost? GetHostOrNull(this MotteApplicationContext context)
        => Accessors(context)?.Host;

    /// <summary>Gets the host object for initialization that needs host lifetime information.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host object.</returns>
    /// <exception cref="InvalidOperationException">
    /// The host did not call <c>InitializeMotteApplicationAsync</c> with a builder that is also an
    /// <see cref="IHost"/>.
    /// </exception>
    public static IHost GetHost(this MotteApplicationContext context)
        => GetHostOrNull(context) ?? throw Missing("host");

    /// <summary>Gets the web hosting environment, or null when the current host is not a web host.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The web hosting environment, or null.</returns>
    public static IWebHostEnvironment? GetEnvironmentOrNull(this MotteApplicationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetService<IWebHostEnvironment>();
    }

    /// <summary>Gets the web hosting environment, for environment-dependent startup behavior.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The web hosting environment.</returns>
    /// <exception cref="InvalidOperationException">The current host is not a web host.</exception>
    public static IWebHostEnvironment GetEnvironment(this MotteApplicationContext context)
        => GetEnvironmentOrNull(context)
            ?? throw new InvalidOperationException("No web hosting environment is registered; module initialization is running outside a web host.");

    /// <summary>Gets the host configuration, for startup code that reads a section outside its own options type.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host configuration.</returns>
    /// <exception cref="InvalidOperationException">No configuration was registered in the host.</exception>
    public static IConfiguration GetConfiguration(this MotteApplicationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetService<IConfiguration>()
            ?? throw new InvalidOperationException("No configuration is registered in the host.");
    }

    /// <summary>Gets the logger factory for startup diagnostics that cannot be constructor-injected.</summary>
    /// <param name="context">Runtime context handed to an application initialization hook.</param>
    /// <returns>The host's logger factory.</returns>
    /// <exception cref="InvalidOperationException">No logging provider was registered in the host.</exception>
    public static ILoggerFactory GetLoggerFactory(this MotteApplicationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetService<ILoggerFactory>()
            ?? throw new InvalidOperationException("No logger factory is registered in the host.");
    }

    static MotteApplicationAccessors? Accessors(MotteApplicationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetService<MotteApplicationAccessors>();
    }

    static InvalidOperationException Missing(string what)
        => new(
            $"No {what} is available during module initialization. The host must call " +
            "await app.InitializeMotteApplicationAsync() after UseMottePipeline() and before starting, so modules " +
            "receive the web host's builders while the pipeline can still accept them.");
}
