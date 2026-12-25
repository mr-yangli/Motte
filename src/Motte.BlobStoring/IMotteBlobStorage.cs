using Motte.Results;

namespace Motte.BlobStoring;

/// <summary>
/// The one object-storage surface applications use: metadata and authorisation included, provider chosen by configuration.
/// </summary>
/// <remarks>
/// <para>
/// Every operation resolves the object through its metadata row, so a key found in a log line or a leaked URL
/// grants nothing on its own (§11.3). Missing rows and rows the caller may not touch answer the same way —
/// <c>Blob.NotFound</c> — because "it exists but you cannot read it" is an existence oracle.
/// </para>
/// <para>
/// Expected failures come back as <see cref="MotteResult{T}"/>: quota exceeded, unknown container, provider
/// unreachable. Programmer errors (null stream, container name outside the whitelist) throw.
/// </para>
/// </remarks>
public interface IMotteBlobStorage
{
    /// <summary>
    /// What the provider serving <paramref name="container"/> can actually do, so a caller can choose signed
    /// access versus proxying. Asked per container because one host runs more than one provider.
    /// </summary>
    MotteBlobCapabilities CapabilitiesFor(string container);

    /// <summary>Stores a new object and its metadata row.</summary>
    ValueTask<MotteResult<MotteBlobMetadata>> SaveAsync(string container, MotteBlobWriteRequest write, CancellationToken cancellationToken = default);

    /// <summary>Returns the metadata for an object the caller may see.</summary>
    ValueTask<MotteResult<MotteBlobMetadata>> FindAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Opens the bytes of an object the caller may read.</summary>
    ValueTask<MotteResult<MotteBlobContent>> OpenAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Removes the bytes and the metadata row. An object that is already gone is not an error.</summary>
    ValueTask<MotteResult<bool>> DeleteAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Mints a time-limited read URL, or reports that this provider cannot, in which case the caller proxies the download.
    /// </summary>
    ValueTask<MotteResult<string>> CreateReadAccessAsync(string id, TimeSpan lifetime, CancellationToken cancellationToken = default);

    /// <summary>
    /// Mints a time-limited read URL pointing at <paramref name="endpoint"/>. Providers that do not know the requested
    /// address answer <see cref="MotteBlobErrorCodes.Unsupported"/> so the caller can fall back to proxying.
    /// </summary>
    ValueTask<MotteResult<string>> CreateReadAccessUrlAsync(
        string id, TimeSpan lifetime, MotteBlobEndpointKind endpoint, CancellationToken cancellationToken = default);
}
