using System.Globalization;
using Microsoft.Extensions.Options;

namespace Motte.Localization;

/// <summary>Resolves requested culture names against the configured supported cultures.</summary>
internal sealed class MotteCultureResolver : IMotteCultureResolver
{
    readonly MotteLocalizationOptions _options;
    readonly Dictionary<string, CultureInfo> _byName;
    readonly IReadOnlyList<CultureInfo> _supported;
    readonly CultureInfo _defaultCulture;

    public MotteCultureResolver(IOptions<MotteLocalizationOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _options = options.Value;
        _byName = new Dictionary<string, CultureInfo>(StringComparer.OrdinalIgnoreCase);
        var supported = new List<CultureInfo>();
        foreach (var name in _options.SupportedCultures)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var culture = CultureInfo.GetCultureInfo(name.Trim());
            if (_byName.TryAdd(culture.Name, culture))
            {
                supported.Add(culture);
            }
        }

        _supported = supported.AsReadOnly();
        _defaultCulture = _byName.TryGetValue(_options.DefaultCulture?.Trim() ?? string.Empty, out var configured)
            ? configured
            : _supported.Count > 0 ? _supported[0] : CultureInfo.GetCultureInfo(MotteCultures.SimplifiedChinese);
    }

    public IReadOnlyList<CultureInfo> SupportedCultures => _supported;

    public CultureInfo DefaultCulture => _defaultCulture;

    public bool TryResolve(string? requestedCulture, out CultureInfo culture)
    {
        culture = null!;
        if (string.IsNullOrWhiteSpace(requestedCulture))
        {
            return false;
        }

        var candidate = requestedCulture.Trim();
        if (_byName.TryGetValue(candidate, out culture!))
        {
            return true;
        }

        CultureInfo requested;
        try
        {
            requested = CultureInfo.GetCultureInfo(candidate);
        }
        catch (Exception exception) when (exception is CultureNotFoundException or ArgumentException)
        {
            return false;
        }

        // A client that says zh-CN or zh-TW means a script variant; matching the parent chain keeps the
        // accepted set closed while still honoring the common region-qualified names.
        for (var parent = requested.Parent; parent is not null && !string.IsNullOrEmpty(parent.Name); parent = parent.Parent)
        {
            if (_byName.TryGetValue(parent.Name, out culture!))
            {
                return true;
            }
        }

        return false;
    }

    public CultureInfo Resolve(string? requestedCulture, string? tenantKey = null)
    {
        if (TryResolve(requestedCulture, out var matched))
        {
            return matched;
        }

        if (!string.IsNullOrWhiteSpace(tenantKey)
            && _options.TenantDefaultCultures.TryGetValue(tenantKey, out var tenantCulture)
            && TryResolve(tenantCulture, out matched))
        {
            return matched;
        }

        return _defaultCulture;
    }

    public CultureInfo Resolve(CultureInfo? requestedCulture)
        => TryResolve(requestedCulture?.Name, out var matched) ? matched : _defaultCulture;
}
