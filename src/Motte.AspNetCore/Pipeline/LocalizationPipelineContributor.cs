using Motte.Localization;

namespace Motte.AspNetCore;

/// <summary>
/// Adds request localization whenever localization services are registered.
/// </summary>
/// <remarks>
/// It runs after tenant resolution so a tenant default culture can be applied, and before authorization and
/// the exception handler so failures answer in the request's culture. The sources themselves are configured
/// explicitly on <see cref="MotteAspNetCoreOptions"/>.
/// </remarks>
public sealed class LocalizationPipelineContributor :
    IMottePipelineContributor
{
    /// <inheritdoc />
    public int Order => MottePipelineOrder.Localization;

    /// <inheritdoc />
    public void Configure(
        MottePipelineContext context
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.IsEnabled(context.Options.UseLocalization, typeof(IMotteStringLocalizer)))
        {
            return;
        }

        if (
            !context.IsResolvable(typeof(IMotteCultureResolver))
            || !context.IsResolvable(typeof(IMotteCurrentCulture))
        )
        {
            context.NoteUnavailable(
                "request localization",
                "localization services are registered but not resolvable."
            );
            return;
        }

        context.Application.UseMotteLocalization();
    }
}
