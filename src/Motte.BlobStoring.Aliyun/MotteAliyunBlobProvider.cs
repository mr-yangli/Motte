using System.Net;
using Aliyun.OSS;
using Aliyun.OSS.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Motte.Conventions;
using Motte.Results;

namespace Motte.BlobStoring.Aliyun;

/// <summary>Stores objects in Aliyun OSS buckets through the native OSS SDK.</summary>
/// <remarks>
/// <para>
/// Logical containers map to <see cref="MotteAliyunBlobOptions.BucketName"/> when configured, or to a bucket
/// named after the container otherwise. Reads and signed URLs both use the SDK's presigned GET support, so a
/// private bucket never needs a public-read policy.
/// </para>
/// <para>
/// The OSS SDK is synchronous for object operations. Writes and deletes therefore run on the calling thread;
/// reads fetch through the presigned URL with an asynchronous HTTP client so large downloads stream without
/// blocking on the SDK's synchronous call.
/// </para>
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteAliyunBlobProvider : IMotteBlobProvider
{
    /// <summary>Named HTTP client used for presigned downloads.</summary>
    public const string HttpClientName = "motte.blob.aliyun";

    const int InternalDownloadExpirySeconds = 60;

    readonly MotteAliyunBlobOptions _options;
    readonly IMotteAliyunOssClientFactory _clientFactory;
    readonly IHttpClientFactory _httpClientFactory;

    /// <summary>Creates the provider over the configured OSS client factory.</summary>
    public MotteAliyunBlobProvider(
        IOptions<MotteAliyunBlobOptions> options,
        IMotteAliyunOssClientFactory clientFactory,
        IHttpClientFactory httpClientFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clientFactory);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _options = options.Value;
        _clientFactory = clientFactory;
        _httpClientFactory = httpClientFactory;
    }

    /// <inheritdoc />
    public string Name => MotteAliyunBlobOptions.ProviderName;

    /// <inheritdoc />
    public MotteBlobCapabilities Capabilities => MotteBlobCapabilities.SignedReadUrls;

    /// <inheritdoc />
    public ValueTask<MotteResult<MotteBlobStored>> WriteAsync(
        string container, string key, Stream source, long length, CancellationToken cancellationToken)
    {
        if (!MotteBlobKey.IsSafeKey(key))
        {
            return ValueTask.FromResult(MotteBlobResults.Failure<MotteBlobStored>(MotteBlobErrorCodes.InvalidKey, "The key is not safe to store."));
        }

        var bucket = ResolveBucket(container);
        if (bucket is null)
        {
            return ValueTask.FromResult(InvalidContainer<MotteBlobStored>(container));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var client = _clientFactory.Create();
            if (_options.CreateBucketIfNotExists && !client.DoesBucketExist(bucket))
            {
                client.CreateBucket(bucket);
            }

            var counting = new CountingReadStream(source);
            var stored = client.PutObject(new PutObjectRequest(bucket, key, counting));
            return ValueTask.FromResult(MotteResult<MotteBlobStored>.Success(new MotteBlobStored(counting.BytesRead, stored?.ETag)));
        }
        catch (Exception exception)
        {
            if (FindException<MotteBlobSizeExceededException>(exception) is { } exceeded)
            {
                throw exceeded;
            }

            if (cancellationToken.IsCancellationRequested && FindException<OperationCanceledException>(exception) is { } canceled)
            {
                throw canceled;
            }

            return ValueTask.FromResult(MotteBlobResults.Unavailable<MotteBlobStored>("The OSS store refused the write.", exception));
        }
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<Stream>> OpenAsync(
        string container, string key, CancellationToken cancellationToken)
    {
        if (!MotteBlobKey.IsSafeKey(key))
        {
            return MotteBlobResults.NotFound<Stream>();
        }

        var bucket = ResolveBucket(container);
        if (bucket is null)
        {
            return InvalidContainer<Stream>(container);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var client = _clientFactory.Create();
            if (!client.DoesObjectExist(bucket, key))
            {
                return MotteBlobResults.NotFound<Stream>();
            }

            var url = client.GeneratePresignedUri(
                bucket, key, DateTime.UtcNow.AddSeconds(InternalDownloadExpirySeconds));
            return await DownloadAsync(url, cancellationToken);
        }
        catch (Exception exception)
        {
            if (IsMissing(exception))
            {
                return MotteBlobResults.NotFound<Stream>();
            }

            return MapFailure<Stream>(exception, cancellationToken, "The OSS store refused the read.");
        }
    }

    /// <inheritdoc />
    public ValueTask<MotteResult<bool>> DeleteAsync(
        string container, string key, CancellationToken cancellationToken)
    {
        if (!MotteBlobKey.IsSafeKey(key))
        {
            return ValueTask.FromResult(MotteBlobResults.Failure<bool>(MotteBlobErrorCodes.InvalidKey, "The key is not safe to delete."));
        }

        var bucket = ResolveBucket(container);
        if (bucket is null)
        {
            return ValueTask.FromResult(InvalidContainer<bool>(container));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var client = _clientFactory.Create();
            if (client.DoesObjectExist(bucket, key))
            {
                client.DeleteObject(bucket, key);
            }

            return ValueTask.FromResult(MotteResult<bool>.Success(true));
        }
        catch (Exception exception) when (IsMissing(exception))
        {
            return ValueTask.FromResult(MotteResult<bool>.Success(true));
        }
        catch (Exception exception)
        {
            return ValueTask.FromResult(MapFailure<bool>(exception, cancellationToken, "The OSS store refused the delete."));
        }
    }

    /// <inheritdoc />
    public ValueTask<MotteResult<string>> CreateReadAccessAsync(
        string container, string key, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        if (!MotteBlobKey.IsSafeKey(key))
        {
            return ValueTask.FromResult(MotteBlobResults.Failure<string>(MotteBlobErrorCodes.InvalidKey, "The key is not safe to sign."));
        }

        var bucket = ResolveBucket(container);
        if (bucket is null)
        {
            return ValueTask.FromResult(InvalidContainer<string>(container));
        }

        if (lifetime <= TimeSpan.Zero || lifetime > MotteBlobStoringOptions.SignedUrlLifetimeCeiling)
        {
            return ValueTask.FromResult(MotteBlobResults.Failure<string>(
                MotteBlobErrorCodes.Unsupported, "OSS presigned read URLs are limited to 7 days."));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var client = _clientFactory.Create();
            var url = client.GeneratePresignedUri(bucket, key, DateTime.UtcNow.Add(lifetime));
            return ValueTask.FromResult(MotteResult<string>.Success(url.ToString()));
        }
        catch (Exception exception)
        {
            return ValueTask.FromResult(MapFailure<string>(exception, cancellationToken, "The OSS store could not sign the read URL."));
        }
    }

    async ValueTask<MotteResult<Stream>> DownloadAsync(Uri url, CancellationToken cancellationToken)
    {
        HttpResponseMessage? response = null;
        try
        {
            var http = _httpClientFactory.CreateClient(HttpClientName);
            response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                response.Dispose();
                response = null;
                return MotteBlobResults.NotFound<Stream>();
            }

            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                response = null;
                return MotteBlobResults.Unavailable<Stream>($"OSS answered HTTP {status} for a presigned read.");
            }

            var content = await response.Content.ReadAsStreamAsync(cancellationToken);
            var owned = new ResponseOwningStream(response, content);
            response = null;
            return MotteResult<Stream>.Success(owned);
        }
        catch (Exception exception)
        {
            response?.Dispose();
            return MapFailure<Stream>(exception, cancellationToken, "The OSS presigned read failed.");
        }
    }

    string? ResolveBucket(string container)
        => MotteAliyunBlobNaming.ResolveBucket(_options, container);

    static MotteResult<T> InvalidContainer<T>(string container) where T : notnull
        => MotteBlobResults.Failure<T>(
            MotteBlobErrorCodes.InvalidContainer,
            $"Container '{container}' cannot be used as an OSS bucket name; configure Motte:BlobStoring:Aliyun:BucketName.");

    static bool IsMissing(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is ServiceException service
                && (string.Equals(service.ErrorCode, "NoSuchKey", StringComparison.Ordinal)
                    || string.Equals(service.ErrorCode, "NoSuchBucket", StringComparison.Ordinal)))
            {
                return true;
            }

            if (current is WebException { Response: HttpWebResponse { StatusCode: HttpStatusCode.NotFound } })
            {
                return true;
            }
        }

        return false;
    }

    static MotteResult<T> MapFailure<T>(Exception exception, CancellationToken cancellationToken, string message) where T : notnull
    {
        if (FindException<MotteBlobSizeExceededException>(exception) is { } exceeded)
        {
            throw exceeded;
        }

        if (cancellationToken.IsCancellationRequested && FindException<OperationCanceledException>(exception) is { } canceled)
        {
            throw canceled;
        }

        return MotteBlobResults.Unavailable<T>(message, exception);
    }

    static TException? FindException<TException>(Exception? exception) where TException : Exception
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is TException match)
            {
                return match;
            }

            if (current is AggregateException aggregate
                && aggregate.InnerExceptions.Select(static inner => FindException<TException>(inner)).FirstOrDefault(static found => found is not null) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    sealed class CountingReadStream(Stream inner) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => BytesRead;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            BytesRead += read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken);
            BytesRead += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            // The caller owns the upload stream; the SDK disposes what it is handed, so do not pass that on.
        }
    }

    sealed class ResponseOwningStream : Stream
    {
        readonly HttpResponseMessage _response;
        readonly Stream _inner;

        public ResponseOwningStream(HttpResponseMessage response, Stream inner)
        {
            _response = response;
            _inner = inner;
        }

        public override bool CanRead => _inner.CanRead;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _inner.ReadAsync(buffer, cancellationToken);

        public override void Flush() => _inner.Flush();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _response.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync();
            _response.Dispose();
            await base.DisposeAsync();
        }
    }
}
