using Motte.Conventions;
using Microsoft.Extensions.DependencyInjection;
using Motte.Results;

namespace Motte.BlobStoring;

/// <summary>
/// Raw byte storage for one provider: no authorisation, no metadata, no tenant logic.
/// </summary>
/// <remarks>
/// Split from <see cref="IMotteBlobStorage"/> so a provider integration cannot quietly decide access rules, and
/// so a test can drive the storage service against a provider without a server. Implementations are discovered by
/// the convention scan and selected by name from <see cref="MotteBlobContainerOptions.Provider"/>.
/// </remarks>
[MotteCollectionContract(ServiceLifetime.Singleton)]
public interface IMotteBlobProvider
{
    /// <summary>Name a container configuration uses to select this provider.</summary>
    string Name { get; }

    /// <summary>What this provider was observed to support, not what its brand implies.</summary>
    MotteBlobCapabilities Capabilities { get; }

    /// <summary>Streams <paramref name="length"/> bytes from <paramref name="source"/> into <paramref name="key"/>.</summary>
    ValueTask<MotteResult<MotteBlobStored>> WriteAsync(string container, string key, Stream source, long length, CancellationToken cancellationToken);

    /// <summary>Opens a readable stream over an existing key.</summary>
    ValueTask<MotteResult<Stream>> OpenAsync(string container, string key, CancellationToken cancellationToken);

    /// <summary>Removes a key. A key that is not there is success.</summary>
    ValueTask<MotteResult<bool>> DeleteAsync(string container, string key, CancellationToken cancellationToken);

    /// <summary>Mints a time-limited read URL. Implementations without <see cref="MotteBlobCapabilities.SignedReadUrls"/> return a failure.</summary>
    ValueTask<MotteResult<string>> CreateReadAccessAsync(string container, string key, TimeSpan lifetime, CancellationToken cancellationToken);
}

/// <summary>What a provider reports after accepting bytes, so the framework can cross-check its own count.</summary>
/// <param name="Length">Bytes the provider says it stored.</param>
/// <param name="Etag">Provider-side version token when it has one, otherwise <see langword="null"/>.</param>
public readonly record struct MotteBlobStored(long Length, string? Etag);
