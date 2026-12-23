using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Motte.Modularity;
using Motte.Options;

namespace Motte.Localization;

/// <summary>
/// Registers the default embedded JSON localization provider, culture resolver, and string localizer.
/// </summary>
/// <remarks>
/// All services use <c>TryAdd</c> so a host that registers its own resource provider, resolver, or localizer
/// keeps that implementation. The module validates options and loads every embedded resource during
/// pre-initialization, so malformed JSON or an invalid culture fails startup instead of the first request.
/// </remarks>
[DependsOn(typeof(MotteLocalizationAbstractionsModule))]
public sealed class MotteLocalizationModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Configuration binding appends to an existing list, while the defaults are already populated.
        // Clear the defaults when configuration names supported cultures so the configured list is the
        // complete accepted set; a host's later code configuration still runs after the binder and wins.
        var supportedSection = context.Configuration?.GetSection(
            $"{MotteLocalizationOptions.SectionName}:{nameof(MotteLocalizationOptions.SupportedCultures)}");
        if (supportedSection is not null && supportedSection.GetChildren().Any())
        {
            context.Services.Configure<MotteLocalizationOptions>(
                static options => options.SupportedCultures.Clear());
        }

        context.Bind<MotteLocalizationOptions>(MotteLocalizationOptions.SectionName)
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        context.Services.TryAddSingleton<IMotteLocalizationResourceProvider, MotteEmbeddedJsonResourceProvider>();
        context.Services.TryAddSingleton<IMotteCultureResolver, MotteCultureResolver>();
        context.Services.TryAddSingleton<IMotteStringLocalizer, MotteStringLocalizer>();
    }

    /// <inheritdoc />
    public override ValueTask OnPreApplicationInitializationAsync(
        MotteApplicationContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var options = context.Services.GetRequiredService<IOptions<MotteLocalizationOptions>>().Value;
        options.Validate();
        _ = context.Services.GetRequiredService<IMotteCultureResolver>();
        _ = context.Services.GetRequiredService<IMotteStringLocalizer>();
        _ = context.Services.GetRequiredService<IMotteLocalizationResourceProvider>().GetResources();
        return ValueTask.CompletedTask;
    }
}
