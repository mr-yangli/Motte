namespace Motte.BlobStoring;

/// <summary>
/// The facts the framework keeps about one stored object, and the only thing callers get to hold on to.
/// </summary>
/// <param name="Id">Opaque identifier the caller uses for every later operation.</param>
/// <param name="Container">Logical bucket the object lives in.</param>
/// <param name="Key">Server-generated provider key. Callers never supply it, and knowing it grants nothing.</param>
/// <param name="DisplayName">The name a download should offer the user, sanitised on the way in.</param>
/// <param name="Length">Bytes stored.</param>
/// <param name="ContentType">As recorded at write time; the framework does not sniff content.</param>
/// <param name="Sha256">Hex digest of the payload, computed while streaming, so a drift is detectable.</param>
/// <param name="Provider">Which provider holds the bytes, recorded because a host may run more than one.</param>
/// <param name="CreationTime">UTC instant of the write.</param>
/// <param name="CreatorId">Subject that wrote it, or <see langword="null"/> for system work.</param>
public sealed record MotteBlobMetadata(
    string Id,
    string Container,
    string Key,
    string DisplayName,
    long Length,
    string? ContentType,
    string Sha256,
    string Provider,
    DateTime CreationTime,
    string? CreatorId);
