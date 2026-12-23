using System.Globalization;

namespace Motte.Localization;

/// <summary>Matches culture names against the configured supported cultures and applies fallbacks.</summary>
public interface IMotteCultureResolver
{
    /// <summary>Gets the configured supported cultures, in configuration order.</summary>
    IReadOnlyList<CultureInfo> SupportedCultures { get; }

    /// <summary>Gets the configured application default culture.</summary>
    CultureInfo DefaultCulture { get; }

    /// <summary>
    /// Tries to match a requested culture name exactly or through its parent chain. Unsupported names return
    /// <see langword="false"/> without applying a fallback.
    /// </summary>
    /// <param name="requestedCulture">A single culture name such as <c>zh-CN</c> or <c>en-US</c>.</param>
    /// <param name="culture">The matched supported culture.</param>
    bool TryResolve(string? requestedCulture, out CultureInfo culture);

    /// <summary>
    /// Resolves a requested culture, falling back to the tenant default culture and then to the application
    /// default culture.
    /// </summary>
    /// <param name="requestedCulture">A single requested culture name, or <see langword="null"/>.</param>
    /// <param name="tenantKey">The resolved tenant key used to look up a tenant default culture.</param>
    CultureInfo Resolve(string? requestedCulture, string? tenantKey = null);

    /// <summary>
    /// Resolves an ambient or explicitly supplied culture to a supported culture, falling back to the
    /// application default culture.
    /// </summary>
    /// <param name="requestedCulture">The culture to match, or <see langword="null"/>.</param>
    CultureInfo Resolve(CultureInfo? requestedCulture);
}
