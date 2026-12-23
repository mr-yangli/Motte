namespace Motte.Localization;

/// <summary>Supplies named localization resources to the localizer.</summary>
/// <remarks>
/// The default provider reads embedded JSON files; a host or module may replace it with another source by
/// registering its own implementation before the application is composed.
/// </remarks>
public interface IMotteLocalizationResourceProvider
{
    /// <summary>Returns every resource set available to the application.</summary>
    IReadOnlyList<MotteLocalizationResource> GetResources();
}
