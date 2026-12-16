namespace Motte.BlobStoring;

/// <summary>
/// Stable codes the blob surface answers with. Changing one is a breaking change for callers that branch on it.
/// </summary>
public static class MotteBlobErrorCodes
{
    /// <summary>No row the caller may see has that identifier. Also the answer to "exists in another tenant".</summary>
    public const string NotFound = "Blob.NotFound";

    /// <summary>The container is not one the host declared.</summary>
    public const string UnknownContainer = "Blob.UnknownContainer";

    /// <summary>The container name broke the naming rules.</summary>
    public const string InvalidContainer = "Blob.InvalidContainer";

    /// <summary>The display name could not be turned into a safe key segment.</summary>
    public const string InvalidKey = "Blob.InvalidKey";

    /// <summary>The payload is larger than the ceiling for that container.</summary>
    public const string TooLarge = "Blob.TooLarge";

    /// <summary>The provider refused or could not be reached.</summary>
    public const string ProviderUnavailable = "Blob.ProviderUnavailable";

    /// <summary>The provider reports a payload that does not match what the row claims.</summary>
    public const string Drift = "Blob.Drift";

    /// <summary>This provider cannot mint the requested access; proxy the bytes instead.</summary>
    public const string Unsupported = "Blob.Unsupported";
}
