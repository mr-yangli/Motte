namespace Motte.BlobStoring;

/// <summary>What a caller hands the framework to store.</summary>
/// <param name="Stream">
/// Payload source. The framework streams from it; it never reads the whole object into memory. <b>The caller owns
/// this stream</b> — the framework does not close it, because the same object is often what the caller still needs
/// to dispose or reuse (an upload request body, a file handle it opened).
/// </param>
/// <param name="DisplayName">Suggested download name, sanitised into the key and stored for display only.</param>
/// <param name="ContentType">Recorded verbatim (or <see langword="null"/>); the framework does not sniff bytes.</param>
/// <param name="DeclaredLength">
/// Optional upper bound the caller asserts. When it exceeds <see cref="MotteBlobStoringOptions.MaxBytes"/> the write
/// is refused before a single byte is read; a stream longer than the bound is refused mid-flight.
/// </param>
public sealed record MotteBlobWriteRequest(
    Stream Stream,
    string DisplayName,
    string? ContentType = null,
    long? DeclaredLength = null);
