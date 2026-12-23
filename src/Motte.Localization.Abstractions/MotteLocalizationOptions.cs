using System.Globalization;

namespace Motte.Localization;

/// <summary>
/// Configures the application's accepted cultures, its default culture, and per-tenant culture fallbacks.
/// </summary>
/// <remarks>
/// <para>
/// Only cultures named in <see cref="SupportedCultures"/> are accepted. Any request source that names
/// another culture is ignored, and resolution falls back to the tenant default and then to
/// <see cref="DefaultCulture"/>.
/// </para>
/// <para>
/// The properties have safe defaults: Simplified Chinese, Traditional Chinese, and English, with Simplified
/// Chinese as the default. Configuration under <c>Motte:Localization</c> may replace the supported list, in
/// which case <see cref="DefaultCulture"/> must be one of the replacement entries.
/// </para>
/// </remarks>
public sealed class MotteLocalizationOptions
{
    /// <summary>Configuration section this type is bound from.</summary>
    public const string SectionName = "Motte:Localization";

    /// <summary>Gets or sets the culture used when no request or tenant culture matches.</summary>
    public string DefaultCulture { get; set; } = MotteCultures.SimplifiedChinese;

    /// <summary>Gets or sets the cultures accepted by resolution and localization lookup.</summary>
    public List<string> SupportedCultures { get; set; } =
    [
        MotteCultures.SimplifiedChinese,
        MotteCultures.TraditionalChinese,
        MotteCultures.English,
    ];

    /// <summary>
    /// Gets the default culture for each tenant key. A tenant default is used after a request source fails
    /// to match and before <see cref="DefaultCulture"/> is used.
    /// </summary>
    public Dictionary<string, string> TenantDefaultCultures { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Validates the configured cultures and tenant fallbacks.</summary>
    /// <exception cref="InvalidOperationException">The configuration contains a blank, invalid, duplicate, or unlisted culture.</exception>
    public void Validate()
    {
        if (SupportedCultures is null || SupportedCultures.Count == 0)
        {
            throw new InvalidOperationException("At least one culture must be listed in SupportedCultures.");
        }

        var supported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in SupportedCultures)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new InvalidOperationException("SupportedCultures cannot contain a blank culture name.");
            }

            var trimmed = name.Trim();
            EnsureValidCulture(trimmed, "SupportedCultures");
            if (!supported.Add(trimmed))
            {
                throw new InvalidOperationException($"Culture '{trimmed}' is listed more than once in SupportedCultures.");
            }
        }

        if (string.IsNullOrWhiteSpace(DefaultCulture))
        {
            throw new InvalidOperationException("DefaultCulture is required.");
        }

        var defaultCulture = DefaultCulture.Trim();
        EnsureValidCulture(defaultCulture, nameof(DefaultCulture));
        if (!supported.Contains(defaultCulture))
        {
            throw new InvalidOperationException(
                $"DefaultCulture '{defaultCulture}' must be listed in SupportedCultures.");
        }

        foreach (var (tenantKey, cultureName) in TenantDefaultCultures)
        {
            if (string.IsNullOrWhiteSpace(tenantKey))
            {
                throw new InvalidOperationException("TenantDefaultCultures cannot contain a blank tenant key.");
            }

            if (string.IsNullOrWhiteSpace(cultureName))
            {
                throw new InvalidOperationException(
                    $"TenantDefaultCultures['{tenantKey}'] must name a culture.");
            }

            var trimmed = cultureName.Trim();
            EnsureValidCulture(trimmed, $"TenantDefaultCultures['{tenantKey}']");
            if (!supported.Contains(trimmed))
            {
                throw new InvalidOperationException(
                    $"TenantDefaultCultures['{tenantKey}'] culture '{trimmed}' must be listed in SupportedCultures.");
            }
        }
    }

    static void EnsureValidCulture(string name, string source)
    {
        try
        {
            _ = CultureInfo.GetCultureInfo(name, predefinedOnly: true);
        }
        catch (Exception exception) when (exception is CultureNotFoundException or ArgumentException)
        {
            throw new InvalidOperationException($"{source} contains invalid culture name '{name}'.", exception);
        }
    }
}
