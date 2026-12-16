namespace Motte.BlobStoring;

/// <summary>
/// What the selected provider can actually do, so callers branch on facts instead of on a provider's name.
/// </summary>
/// <remarks>
/// MinIO and Aliyun OSS are not assumed to agree on anything (§11.3): a capability flag is set only after the
/// behaviour was exercised against that provider, and an absent flag means the framework proxies the work
/// rather than pretending the endpoint exists.
/// </remarks>
[Flags]
public enum MotteBlobCapabilities
{
    /// <summary>No optional capability. Reads and writes go through the application.</summary>
    None = 0,

    /// <summary>The provider can mint a URL that grants a third party time-limited read access.</summary>
    SignedReadUrls = 1,

    /// <summary>The provider can mint a URL that grants a third party time-limited write access.</summary>
    SignedWriteUrls = 2,

    /// <summary>Size and content type can be read without downloading the payload.</summary>
    Stat = 4,
}
