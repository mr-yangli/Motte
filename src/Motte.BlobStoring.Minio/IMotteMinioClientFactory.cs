using Minio;

namespace Motte.BlobStoring.Minio;

/// <summary>Creates cached MinIO clients for the configured default, public and intranet endpoints.</summary>
public interface IMotteMinioClientFactory
{
    /// <summary>
    /// Returns the client for <paramref name="endpoint"/>. Throws <see cref="InvalidOperationException"/> when that
    /// endpoint was not configured.
    /// </summary>
    IMinioClient Create(MotteBlobEndpointKind endpoint);
}
