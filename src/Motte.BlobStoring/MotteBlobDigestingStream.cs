using System.Security.Cryptography;

namespace Motte.BlobStoring;

/// <summary>
/// Reads a payload once, hashing and counting as the provider pulls, so a large upload never lands in memory.
/// </summary>
/// <remarks>
/// The digest is only complete after the consumer reached the end, which is exactly when the storage layer needs
/// it: the metadata row is written after the bytes. A two-pass design (hash first, then upload) would have to
/// buffer or re-read the source, and the size gate this family promises depends on neither happening.
/// </remarks>
public sealed class MotteBlobDigestingStream(Stream inner, long maxBytes) : Stream
{
    readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    /// <summary>Bytes handed to the consumer so far.</summary>
    public long BytesRead { get; private set; }

    /// <summary>Hex SHA-256 of everything read so far.</summary>
    public string Sha256Hex => Convert.ToHexString(_hash.GetHashAndReset());

    /// <summary>Bytes the inner stream still has when it can report its length, or <see langword="null"/> otherwise.</summary>
    public long? TryGetRemainingLength()
    {
        try
        {
            return inner.Length - inner.Position;
        }
        catch (Exception exception) when (exception is NotSupportedException or ObjectDisposedException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public override bool CanRead => inner.CanRead;

    /// <inheritdoc />
    public override bool CanSeek => false;

    /// <inheritdoc />
    public override bool CanWrite => false;

    /// <inheritdoc />
    public override long Length => inner.Length;

    /// <inheritdoc />
    public override long Position
    {
        get => BytesRead;
        set => throw new NotSupportedException();
    }

    /// <inheritdoc />
    public override int Read(byte[] buffer, int offset, int count)
        => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    /// <inheritdoc />
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken);
        if (read > 0)
        {
            if (BytesRead + read > maxBytes)
            {
                // Refused mid-flight rather than after the upload: the alternative is storing bytes that are
                // already known to be over the ceiling, then deleting them.
                throw new MotteBlobSizeExceededException(maxBytes);
            }

            _hash.AppendData(buffer.Span[..read]);
            BytesRead += read;
        }

        return read;
    }

    /// <inheritdoc />
    public override void Flush() => inner.Flush();

    /// <inheritdoc />
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc />
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hash.Dispose();
        }

        base.Dispose(disposing);
    }
}
