using System.Globalization;

namespace Motte.Localization;

/// <summary>The result of a localization lookup.</summary>
/// <param name="Name">The requested message key.</param>
/// <param name="Value">The localized text, or <paramref name="Name"/> when no entry was found.</param>
/// <param name="Culture">The supported culture the lookup resolved to.</param>
/// <param name="ResourceNotFound">Whether no entry matched the key in any fallback culture.</param>
public sealed record MotteLocalizedString(
    string Name,
    string Value,
    CultureInfo Culture,
    bool ResourceNotFound);
