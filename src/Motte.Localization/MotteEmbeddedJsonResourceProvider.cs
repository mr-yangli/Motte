using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Motte.Conventions;

namespace Motte.Localization;

/// <summary>
/// Discovers embedded JSON resources named <c>&lt;root&gt;.Localization.&lt;culture&gt;.json</c> in the
/// assemblies resolved by the convention scan and exposes their flattened entries.
/// </summary>
internal sealed class MotteEmbeddedJsonResourceProvider : IMotteLocalizationResourceProvider
{
    const string Marker = ".Localization.";
    const string JsonSuffix = ".json";

    readonly Lazy<IReadOnlyList<MotteLocalizationResource>> _resources;

    public MotteEmbeddedJsonResourceProvider(MotteConventionReport? report = null)
    {
        var assemblies = report?.Assemblies is { Count: > 0 } scanned ? scanned : null;
        _resources = new(
            () => Load(assemblies),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public IReadOnlyList<MotteLocalizationResource> GetResources() => _resources.Value;

    static IReadOnlyList<MotteLocalizationResource> Load(IReadOnlyList<Assembly>? scanSet)
    {
        var resources = new List<MotteLocalizationResource>();
        var seen = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        var assemblies = scanSet ?? AppDomain.CurrentDomain.GetAssemblies();
        foreach (var assembly in assemblies
            .Where(static assembly => !assembly.IsDynamic)
            .Distinct()
            .OrderBy(static assembly => assembly.FullName, StringComparer.Ordinal))
        {
            string[] names;
            try
            {
                names = assembly.GetManifestResourceNames();
            }
            catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
            {
                continue;
            }

            foreach (var manifestName in names.OrderBy(static name => name, StringComparer.Ordinal))
            {
                if (!TryParseManifestName(manifestName, out var resourceName, out var cultureName))
                {
                    continue;
                }

                using var stream = assembly.GetManifestResourceStream(manifestName)
                    ?? throw new InvalidOperationException(
                        $"Embedded localization resource '{manifestName}' could not be opened from assembly '{assembly.FullName}'.");
                var values = ReadValues(stream, manifestName);

                if (!seen.TryGetValue(resourceName, out var cultures))
                {
                    cultures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    seen.Add(resourceName, cultures);
                }

                if (cultures.TryGetValue(cultureName, out var previous))
                {
                    throw new InvalidOperationException(
                        $"Localization resource '{resourceName}' for culture '{cultureName}' is declared by both "
                        + $"'{previous}' and '{manifestName}'.");
                }

                cultures.Add(cultureName, manifestName);
                resources.Add(new MotteLocalizationResource(resourceName, cultureName, values));
            }
        }

        return resources.AsReadOnly();
    }

    static bool TryParseManifestName(string manifestName, out string resourceName, out string cultureName)
    {
        resourceName = string.Empty;
        cultureName = string.Empty;
        if (!manifestName.EndsWith(JsonSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var markerIndex = manifestName.LastIndexOf(Marker, StringComparison.Ordinal);
        if (markerIndex <= 0)
        {
            return false;
        }

        resourceName = manifestName[..markerIndex];
        var tail = manifestName[(markerIndex + Marker.Length)..^JsonSuffix.Length];
        if (tail.Length == 0 || tail.Contains('.') || tail.Contains('/') || tail.Contains('\\'))
        {
            throw new InvalidOperationException(
                $"Embedded localization resource '{manifestName}' must be named "
                + "'<root>.Localization.<culture>.json' with a single culture segment before '.json'.");
        }

        try
        {
            _ = CultureInfo.GetCultureInfo(tail, predefinedOnly: true);
        }
        catch (Exception exception) when (exception is CultureNotFoundException or ArgumentException)
        {
            throw new InvalidOperationException(
                $"Embedded localization resource '{manifestName}' names invalid culture '{tail}'.",
                exception);
        }

        cultureName = tail;
        return true;
    }

    static IReadOnlyDictionary<string, string> ReadValues(Stream stream, string manifestName)
    {
        try
        {
            using var document = JsonDocument.Parse(
                stream,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException(
                    $"Embedded localization resource '{manifestName}' must contain a JSON object at its root.");
            }

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            Flatten(document.RootElement, string.Empty, values, manifestName);
            return values;
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"Embedded localization resource '{manifestName}' is not valid JSON: {exception.Message}",
                exception);
        }
    }

    static void Flatten(JsonElement element, string prefix, Dictionary<string, string> values, string manifestName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name))
            {
                throw new InvalidOperationException(
                    $"Embedded localization resource '{manifestName}' contains a blank message key.");
            }

            var key = prefix.Length == 0 ? property.Name : $"{prefix}.{property.Name}";
            switch (property.Value.ValueKind)
            {
                case JsonValueKind.String:
                    if (!values.TryAdd(key, property.Value.GetString()!))
                    {
                        throw new InvalidOperationException(
                            $"Embedded localization resource '{manifestName}' declares message key '{key}' more than once.");
                    }

                    break;
                case JsonValueKind.Object:
                    Flatten(property.Value, key, values, manifestName);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Embedded localization resource '{manifestName}' message '{key}' must be a string or an object of strings, not {property.Value.ValueKind}.");
            }
        }
    }
}
