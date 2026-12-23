using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Motte.Localization;
using Motte.MultiTenancy;

namespace Motte.AspNetCore.Localization;

/// <summary>
/// Resolves the request culture from explicitly configured sources and applies it to the remaining pipeline.
/// </summary>
/// <remarks>
/// The culture is exposed through <see cref="IMotteCurrentCulture"/> and the current thread for
/// the awaited remainder of the request, then restored. A client-supplied value outside the configured
/// supported cultures is ignored rather than trusted.
/// </remarks>
public sealed class MotteRequestLocalizationMiddleware(RequestDelegate next)
{
    /// <summary>Resolves and applies the request culture.</summary>
    /// <param name="httpContext">The current HTTP context.</param>
    /// <param name="resolver">Matches requested culture names against the configured supported cultures.</param>
    /// <param name="currentCulture">Ambient culture holder changed for the duration of the request.</param>
    /// <param name="currentTenant">The resolved tenant, supplying its default culture when a request source does not match.</param>
    /// <param name="options">Pipeline switches, including the explicitly enabled culture sources.</param>
    /// <returns>A task that completes when the rest of the pipeline has run.</returns>
    public async Task InvokeAsync(
        HttpContext httpContext,
        IMotteCultureResolver resolver,
        IMotteCurrentCulture currentCulture,
        ICurrentTenant currentTenant,
        IOptions<MotteAspNetCoreOptions> options)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(currentCulture);
        ArgumentNullException.ThrowIfNull(currentTenant);
        ArgumentNullException.ThrowIfNull(options);

        var settings = options.Value;
        var requested = ResolveFromSources(httpContext.Request, resolver, settings);
        var culture = resolver.Resolve(requested?.Name, currentTenant.Key);

        var previousCulture = CultureInfo.CurrentCulture;
        var previousUICulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            using (currentCulture.Change(culture))
            {
                await next(httpContext);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUICulture;
        }
    }

    static CultureInfo? ResolveFromSources(
        HttpRequest request,
        IMotteCultureResolver resolver,
        MotteAspNetCoreOptions options)
    {
        var cookieName = options.CultureCookieName;
        if (!string.IsNullOrWhiteSpace(cookieName)
            && request.Cookies.TryGetValue(cookieName.Trim(), out var cookieValue)
            && resolver.TryResolve(cookieValue, out var cookieCulture))
        {
            return cookieCulture;
        }

        if (!options.UseAcceptLanguageHeader)
        {
            return null;
        }

        foreach (var candidate in ParseAcceptLanguage(request.Headers.AcceptLanguage.ToString()))
        {
            if (resolver.TryResolve(candidate, out var culture))
            {
                return culture;
            }
        }

        return null;
    }

    static IReadOnlyList<string> ParseAcceptLanguage(string header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return [];
        }

        var candidates = new List<(string Name, double Quality, int Index)>();
        var index = 0;
        foreach (var segment in header.Split(','))
        {
            var parts = segment.Split(';', 2);
            var name = parts[0].Trim();
            if (name.Length == 0 || name == "*")
            {
                index++;
                continue;
            }

            var quality = 1d;
            if (parts.Length == 2)
            {
                var parameter = parts[1].Trim();
                if (parameter.StartsWith("q=", StringComparison.OrdinalIgnoreCase))
                {
                    if (!double.TryParse(
                            parameter[2..].Trim(),
                            NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture,
                            out quality)
                        || quality < 0
                        || quality > 1)
                    {
                        index++;
                        continue;
                    }
                }
            }

            if (quality > 0)
            {
                candidates.Add((name, quality, index));
            }

            index++;
        }

        return candidates
            .OrderByDescending(static candidate => candidate.Quality)
            .ThenBy(static candidate => candidate.Index)
            .Select(static candidate => candidate.Name)
            .ToArray();
    }
}
