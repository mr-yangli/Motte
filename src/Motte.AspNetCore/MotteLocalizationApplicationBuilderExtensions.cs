using Microsoft.AspNetCore.Builder;
using Motte.AspNetCore.Localization;

namespace Motte.AspNetCore;

/// <summary>Pipeline registration for request localization.</summary>
public static class MotteLocalizationApplicationBuilderExtensions
{
    /// <summary>
    /// Resolves the request's culture from the configured sources and makes it ambient for the rest of the
    /// pipeline.
    /// </summary>
    /// <remarks>
    /// The cookie source, when named, is tried before <c>Accept-Language</c>. Only cultures listed in
    /// <c>Motte:Localization:SupportedCultures</c> are accepted; otherwise resolution falls back to the
    /// tenant default culture and then to the application default culture.
    /// </remarks>
    /// <param name="application">The application builder.</param>
    public static IApplicationBuilder UseMotteLocalization(this IApplicationBuilder application)
    {
        ArgumentNullException.ThrowIfNull(application);
        return application.UseMiddleware<MotteRequestLocalizationMiddleware>();
    }
}
