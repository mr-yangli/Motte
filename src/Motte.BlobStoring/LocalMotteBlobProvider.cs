using Microsoft.Extensions.Options;
using Motte.Results;

namespace Motte.BlobStoring;

/// <summary>
/// Stores objects under one directory tree. The development and test provider, and the fallback for hosts that
/// have no bucket yet.
/// </summary>
/// <remarks>
/// <para>
/// The root is joined to a key only after <see cref="MotteBlobKey.IsSafeKey"/> passes, and the combined path is
/// re-checked to still sit inside the root. Without that second check a provider meant for development becomes an
/// arbitrary file read.
/// </para>
/// <para>
/// It declares no <see cref="MotteBlobCapabilities.SignedReadUrls"/>: there is no issuer here that a third party
/// could trust, so callers get the unsupported code and proxy the download themselves.
/// </para>
/// </remarks>
public sealed class LocalMotteBlobProvider(IOptions<MotteBlobStoringOptions> options) : IMotteBlobProvider
{
    /// <inheritdoc />
    public string Name => MotteBlobStoringOptions.LocalProviderName;

    /// <inheritdoc />
    public MotteBlobCapabilities Capabilities => MotteBlobCapabilities.None;

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobStored>> WriteAsync(
        string container, string key, Stream source, long length, CancellationToken cancellationToken)
    {
        var path = Resolve(key);
        if (path is null)
        {
            return MotteBlobResults.Failure<MotteBlobStored>(MotteBlobErrorCodes.InvalidKey, "The key escapes the configured root.");
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
            var buffer = new byte[options.Value.BufferSize];
            long written = 0;
            try
            {
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    written += read;
                }
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException
                || exception is MotteBlobSizeExceededException)
            {
                // A half-written object has no metadata row, so nothing can ever name or delete it. Removing it
                // here is the only accounting this provider has.
                target.Dispose();
                                TryDelete(path);
                throw;
            }

            return MotteResult<MotteBlobStored>.Success(new MotteBlobStored(written, null));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            && exception is not MotteBlobSizeExceededException)
        {
            // A ceiling breach is the caller's problem, not an outage: it belongs to the storage layer's
            // Blob.TooLarge, so this provider lets it through untouched.
            return MotteBlobResults.Unavailable<MotteBlobStored>("The local store refused the write.", exception);
        }
    }

    /// <inheritdoc />
    public ValueTask<MotteResult<Stream>> OpenAsync(string container, string key, CancellationToken cancellationToken)
    {
        var path = Resolve(key);
        if (path is null || !File.Exists(path))
        {
            return ValueTask.FromResult(MotteBlobResults.NotFound<Stream>());
        }

        try
        {
            Stream opened = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, options.Value.BufferSize, FileOptions.Asynchronous);
            return ValueTask.FromResult(MotteResult<Stream>.Success(opened));
        }
        catch (FileNotFoundException)
        {
            // The check above and this open are not one atomic step. A vanished object answers like an absent
            // one, which is what the rest of this family promises.
            return ValueTask.FromResult(MotteBlobResults.NotFound<Stream>());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ValueTask.FromResult(MotteBlobResults.Unavailable<Stream>("The local store refused the read.", exception));
        }
    }

    /// <inheritdoc />
    public ValueTask<MotteResult<bool>> DeleteAsync(string container, string key, CancellationToken cancellationToken)
    {
        var path = Resolve(key);
        if (path is null)
        {
            return ValueTask.FromResult(MotteBlobResults.Failure<bool>(MotteBlobErrorCodes.InvalidKey, "The key escapes the configured root."));
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return ValueTask.FromResult(MotteResult<bool>.Success(true));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ValueTask.FromResult(MotteBlobResults.Unavailable<bool>("The local store refused the delete.", exception));
        }
    }

    /// <inheritdoc />
    public ValueTask<MotteResult<string>> CreateReadAccessAsync(
        string container, string key, TimeSpan lifetime, CancellationToken cancellationToken)
        => ValueTask.FromResult(MotteBlobResults.Failure<string>(
            MotteBlobErrorCodes.Unsupported, "The local provider cannot mint a URL a third party would trust."));

    string? Resolve(string key)
    {
        var root = options.Value.LocalRoot;
        if (string.IsNullOrEmpty(root) || !MotteBlobKey.IsSafeKey(key))
        {
            return null;
        }

        // A configured root almost always carries a trailing separator, and GetFullPath keeps it. Comparing
        // against root + separator would then never match and every operation would report a path escape.
        var boundary = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(boundary, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Nothing left to report: the original failure is the one the caller needs.
        }
    }
}
