namespace Motte.BlobStoring;

/// <summary>
/// Thrown when a payload passes its container's ceiling while it is being read.
/// </summary>
/// <remarks>
/// A dedicated type rather than a plain <see cref="IOException"/> because providers translate I/O trouble into
/// "unavailable" as a matter of course. A size refusal is the caller's fault, not the bucket's, and conflating
/// them would report a quota breach as an outage.
/// </remarks>
public sealed class MotteBlobSizeExceededException(long maxBytes)
    : IOException($"The stream passed its ceiling of {maxBytes} bytes.")
{
    /// <summary>The ceiling that was passed.</summary>
    public long MaxBytes { get; } = maxBytes;
}
