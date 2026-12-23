using System.Globalization;

namespace Motte.Localization;

/// <summary>Exposes the ambient culture for the current execution flow.</summary>
/// <remarks>
/// The ambient culture is flow-local. A background job or queue consumer starts in its own flow and therefore
/// sees the configured default culture instead of a culture adopted by the request that queued the work. Pass
/// the target culture explicitly when localizing a notification produced by background work.
/// </remarks>
public interface IMotteCurrentCulture
{
    /// <summary>Gets the configured default culture or the culture selected for the current execution flow.</summary>
    CultureInfo Culture { get; }

    /// <summary>
    /// Selects a supported culture for the remainder of the current flow and restores the previous value when
    /// the returned scope is disposed.
    /// </summary>
    /// <param name="culture">
    /// A supported culture, or <see langword="null"/> to restore the configured default culture.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="culture"/> is not one of the configured supported cultures.</exception>
    IDisposable Change(CultureInfo? culture);
}
