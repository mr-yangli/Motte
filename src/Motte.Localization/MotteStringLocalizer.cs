using System.Globalization;
using Microsoft.Extensions.Options;

namespace Motte.Localization;

/// <summary>Looks up keys in collected resources with culture and shared-resource fallback.</summary>
internal sealed class MotteStringLocalizer : IMotteStringLocalizer
{
    internal const string DefaultResourceName = "Motte.Localization";

    readonly Dictionary<string, Dictionary<string, IReadOnlyDictionary<string, string>>> _resources;
    readonly HashSet<string> _supportedNames;
    readonly IMotteCultureResolver _resolver;
    readonly IMotteCurrentCulture _currentCulture;

    public MotteStringLocalizer(
        IMotteLocalizationResourceProvider provider,
        IOptions<MotteLocalizationOptions> options,
        IMotteCultureResolver resolver,
        IMotteCurrentCulture currentCulture)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(currentCulture);

        _resolver = resolver;
        _currentCulture = currentCulture;
        _supportedNames = new HashSet<string>(
            resolver.SupportedCultures.Select(static culture => culture.Name),
            StringComparer.OrdinalIgnoreCase);
        _resources = new Dictionary<string, Dictionary<string, IReadOnlyDictionary<string, string>>>(StringComparer.Ordinal);

        foreach (var resource in provider.GetResources())
        {
            ArgumentNullException.ThrowIfNull(resource);
            ArgumentException.ThrowIfNullOrWhiteSpace(resource.Name);
            ArgumentException.ThrowIfNullOrWhiteSpace(resource.Culture);
            ArgumentNullException.ThrowIfNull(resource.Values);

            if (!_resources.TryGetValue(resource.Name, out var cultures))
            {
                cultures = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                _resources.Add(resource.Name, cultures);
            }

            if (!cultures.TryAdd(resource.Culture, resource.Values))
            {
                throw new InvalidOperationException(
                    $"Localization resource '{resource.Name}' for culture '{resource.Culture}' is declared more than once.");
            }
        }
    }

    public MotteLocalizedString GetString(string name)
        => GetString(DefaultResourceName, name, culture: null);

    public MotteLocalizedString GetString(string name, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return GetString(DefaultResourceName, name, culture);
    }

    public MotteLocalizedString GetString(string resourceName, string name, CultureInfo? culture = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var resolved = _resolver.Resolve(culture ?? _currentCulture.Culture);
        foreach (var candidateResource in ResourceChain(resourceName))
        {
            if (!_resources.TryGetValue(candidateResource, out var cultures))
            {
                continue;
            }

            foreach (var candidateCulture in CultureChain(resolved))
            {
                if (cultures.TryGetValue(candidateCulture, out var values)
                    && values.TryGetValue(name, out var value))
                {
                    return new MotteLocalizedString(name, value, resolved, ResourceNotFound: false);
                }
            }
        }

        return new MotteLocalizedString(name, name, resolved, ResourceNotFound: true);
    }

    IEnumerable<string> ResourceChain(string resourceName)
    {
        yield return resourceName;
        if (!string.Equals(resourceName, DefaultResourceName, StringComparison.Ordinal))
        {
            yield return DefaultResourceName;
        }
    }

    IEnumerable<string> CultureChain(CultureInfo culture)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var current = culture; current is not null && !string.IsNullOrEmpty(current.Name); current = current.Parent)
        {
            if (_supportedNames.Contains(current.Name) && seen.Add(current.Name))
            {
                yield return current.Name;
            }
        }

        var defaultCulture = _resolver.DefaultCulture;
        if (_supportedNames.Contains(defaultCulture.Name) && seen.Add(defaultCulture.Name))
        {
            yield return defaultCulture.Name;
        }
    }
}
