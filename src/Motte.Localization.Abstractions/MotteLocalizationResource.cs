namespace Motte.Localization;

/// <summary>One named resource set for one culture.</summary>
/// <param name="Name">Logical resource name used by localizer callers.</param>
/// <param name="Culture">Culture name the entries are written in.</param>
/// <param name="Values">Message key to text map for this culture.</param>
public sealed record MotteLocalizationResource(
    string Name,
    string Culture,
    IReadOnlyDictionary<string, string> Values);
