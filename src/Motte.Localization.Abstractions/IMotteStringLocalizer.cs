using System.Globalization;

namespace Motte.Localization;

/// <summary>Looks up localized messages for a culture.</summary>
public interface IMotteStringLocalizer
{
    /// <summary>Looks up <paramref name="name"/> in the framework's shared resource for the ambient culture.</summary>
    /// <param name="name">The message key.</param>
    MotteLocalizedString GetString(string name);

    /// <summary>Looks up <paramref name="name"/> in the framework's shared resource for an explicit culture.</summary>
    /// <param name="name">The message key.</param>
    /// <param name="culture">The target culture; unsupported names resolve to the configured default.</param>
    MotteLocalizedString GetString(string name, CultureInfo culture);

    /// <summary>
    /// Looks up <paramref name="name"/> in a named resource, falling back through supported parent cultures,
    /// the application default culture, and finally the framework shared resource.
    /// </summary>
    /// <param name="resourceName">The logical resource name, such as the module root namespace.</param>
    /// <param name="name">The message key.</param>
    /// <param name="culture">
    /// The target culture, or <see langword="null"/> to use the ambient current culture.
    /// </param>
    MotteLocalizedString GetString(string resourceName, string name, CultureInfo? culture = null);
}
