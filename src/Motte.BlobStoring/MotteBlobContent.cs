namespace Motte.BlobStoring;

/// <summary>An open object: its metadata and a readable stream over its bytes.</summary>
/// <param name="Metadata">The row the access was authorised against.</param>
/// <param name="Stream">The payload. It is never a buffer of the whole object.</param>
public sealed record MotteBlobContent(MotteBlobMetadata Metadata, Stream Stream) : IAsyncDisposable
{
    /// <summary>Disposes the payload stream. The metadata is a value and needs nothing.</summary>
    public ValueTask DisposeAsync() => Stream.DisposeAsync();
}
