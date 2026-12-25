namespace Motte.BlobStoring;

/// <summary>Which network address a signed read URL should use.</summary>
public enum MotteBlobEndpointKind
{
    /// <summary>The provider's default endpoint, preserving the single-endpoint behaviour.</summary>
    Default = 0,

    /// <summary>An endpoint reachable from the public internet.</summary>
    Public = 1,

    /// <summary>An endpoint reachable only from the private or local network.</summary>
    Intranet = 2,
}
