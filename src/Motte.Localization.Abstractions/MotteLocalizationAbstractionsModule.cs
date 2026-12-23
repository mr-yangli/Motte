using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Modularity;

namespace Motte.Localization;

/// <summary>
/// Registers the provider-neutral localization options and ambient culture holder.
/// </summary>
/// <remarks>
/// This module carries no resources and no culture resolver on its own; add <c>Motte.Localization</c> for the
/// default embedded JSON provider, resolver, and string localizer.
/// </remarks>
public sealed class MotteLocalizationAbstractionsModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Services.AddOptions<MotteLocalizationOptions>();
        context.Services.TryAddSingleton<IMotteCurrentCulture, MotteCurrentCulture>();
    }
}
