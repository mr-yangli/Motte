using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;
using Motte.Conventions;
using Motte.Results;
using System.Net;

namespace Motte.BlobStoring.Minio;

/// <summary>Stores objects in MinIO buckets through the official MinIO .NET SDK.</summary>
/// <remarks>
/// <para>
/// Each logical Motte container maps to <see cref="MotteMinioBlobOptions.BucketName"/> when configured, or to
/// a bucket named after the container otherwise. Keys are the framework-generated ones, which already start
/// with the container segment, so one shared bucket still keeps containers apart.
/// </para>
/// <para>
/// Reads and signed URLs both go through <c>PresignedGetObjectAsync</c>: the SDK's own GET callback cannot
/// hand a live stream back to the caller, and a presigned URL is what the capability flag promises. Presigned
/// URLs are only minted after the framework's metadata-row authorisation has already succeeded.
/// </para>
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteMinioBlobProvider : IMotteBlobProvider
{
    /// <summary>Named HTTP client used for SDK requests and presigned downloads.</summary>
    public const string HttpClientName = "motte.blob.minio";

    const int InternalDownloadExpirySeconds = 60;
    const long MultipartCleanupThresholdBytes = 5L * 1024 * 1024;
    static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);

    readonly MotteMinioBlobOptions _options;
    readonly IMotteMinioClientFactory _clientFactory;
    readonly IHttpClientFactory _httpClientFactory;

    /// <summary>Creates the provider over a configured MinIO client factory.</summary>
    public MotteMinioBlobProvider(
        IOptions<MotteMinioBlobOptions> options,
        IMotteMinioClientFactory clientFactory,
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
    public string Name => MotteMinioBlobOptions.ProviderName;

    /// <inheritdoc />
    public MotteBlobCapabilities Capabilities => MotteBlobCapabilities.SignedReadUrls;

    /// <inheritdoc />
    public async ValueTask<MotteResult<MotteBlobStored>> WriteAsync(
        string container, string key, Stream source, long length, CancellationToken cancellationToken)
    {
        if (!MotteBlobKey.IsSafeKey(key))
        {
            return MotteBlobResults.Failure<MotteBlobStored>(MotteBlobErrorCodes.InvalidKey, "The key is not safe to store.");
        }

        var bucket = ResolveBucket(container);
        if (bucket is null)
        {
            return InvalidContainer<MotteBlobStored>(container);
        }

        var uploadAttempted = false;
        long objectSize = -1;
        IMinioClient? client = null;
        try
        {
            client = _clientFactory.Create(MotteBlobEndpointKind.Default);
            if (_options.CreateBucketIfNotExists)
            {
                await EnsureBucketAsync(client, bucket, cancellationToken);
            }

            var counting = new CountingReadStream(source);
            objectSize = length >= 0 ? length : TryGetLength(source);
            uploadAttempted = true;
            var response = await client.PutObjectAsync(
                new PutObjectArgs()
                    .WithBucket(bucket)
                    .WithObject(key)
                    .WithStreamData(counting)
                    .WithObjectSize(objectSize),
                cancellationToken);
            return MotteResult<MotteBlobStored>.Success(new MotteBlobStored(counting.BytesRead, response?.Etag));
        }
        catch (Exception exception)
        {
            if (uploadAttempted && client is not null && MayHaveStartedMultipartUpload(objectSize))
            {
                await TryRemoveIncompleteUploadAsync(client, bucket, key);
            }

            return MapFailure<MotteBlobStored>(exception, cancellationToken, "The MinIO store refused the write.");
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
            await _clientFactory.Create(MotteBlobEndpointKind.Default).StatObjectAsync(
                new StatObjectArgs().WithBucket(bucket).WithObject(key), cancellationToken);
        }
        catch (Exception exception)
        {
            if (exception is ObjectNotFoundException or BucketNotFoundException)
            {
                return MotteBlobResults.NotFound<Stream>();
            }

            return MapFailure<Stream>(exception, cancellationToken, "The MinIO store refused the read.");
        }

        try
        {
            var url = await _clientFactory.Create(MotteBlobEndpointKind.Default).PresignedGetObjectAsync(
                new PresignedGetObjectArgs()
                    .WithBucket(bucket)
                    .WithObject(key)
                    .WithExpiry(InternalDownloadExpirySeconds));
            return await DownloadAsync(url, cancellationToken);
        }
        catch (Exception exception)
        {
            return MapFailure<Stream>(exception, cancellationToken, "The MinIO store refused the read.");
        }
    }

    /// <inheritdoc />
    public async ValueTask<MotteResult<bool>> DeleteAsync(
        string container, string key, CancellationToken cancellationToken)
    {
        if (!MotteBlobKey.IsSafeKey(key))
        {
            return MotteBlobResults.Failure<bool>(MotteBlobErrorCodes.InvalidKey, "The key is not safe to delete.");
        }

        var bucket = ResolveBucket(container);
        if (bucket is null)
        {
            return InvalidContainer<bool>(container);
        }

        try
        {
            await _clientFactory.Create(MotteBlobEndpointKind.Default).RemoveObjectAsync(
                new RemoveObjectArgs().WithBucket(bucket).WithObject(key), cancellationToken);
            return MotteResult<bool>.Success(true);
        }
        catch (Exception exception) when (exception is ObjectNotFoundException or BucketNotFoundException)
        {
            // A missing bucket has no object under that key; the caller asked for absence and got it.
            return MotteResult<bool>.Success(true);
        }
        catch (Exception exception)
        {
            return MapFailure<bool>(exception, cancellationToken, "The MinIO store refused the delete.");
        }
    }

    /// <inheritdoc />
    public ValueTask<MotteResult<string>> CreateReadAccessAsync(
        string container, string key, TimeSpan lifetime, CancellationToken cancellationToken)
        => CreateReadAccessUrlAsync(container, key, lifetime, MotteBlobEndpointKind.Default, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<MotteResult<string>> CreateReadAccessUrlAsync(
        string container, string key, TimeSpan lifetime, MotteBlobEndpointKind endpoint, CancellationToken cancellationToken)
    {
        if (!MotteBlobKey.IsSafeKey(key))
        {
            return MotteBlobResults.Failure<string>(MotteBlobErrorCodes.InvalidKey, "The key is not safe to sign.");
        }

        var bucket = ResolveBucket(container);
        if (bucket is null)
        {
            return InvalidContainer<string>(container);
        }

        if (lifetime <= TimeSpan.Zero || lifetime > MotteBlobStoringOptions.SignedUrlLifetimeCeiling)
        {
            return MotteBlobResults.Failure<string>(
                MotteBlobErrorCodes.Unsupported, "MinIO presigned read URLs are limited to 7 days.");
        }

        if (string.IsNullOrWhiteSpace(MotteMinioBlobNaming.ResolveEndpoint(_options, endpoint)))
        {
            return MotteBlobResults.Failure<string>(
                MotteBlobErrorCodes.Unsupported, $"No MinIO endpoint is configured for {endpoint} read URLs.");
        }

        var seconds = Math.Max(1, (int)Math.Ceiling(lifetime.TotalSeconds));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var url = await _clientFactory.Create(endpoint).PresignedGetObjectAsync(
                new PresignedGetObjectArgs()
                    .WithBucket(bucket)
                    .WithObject(key)
                    .WithExpiry(seconds));
            return MotteResult<string>.Success(url);
        }
        catch (Exception exception)
        {
            return MapFailure<string>(exception, cancellationToken, "The MinIO store could not sign the read URL.");
        }
    }

    async Task EnsureBucketAsync(IMinioClient client, string bucket, CancellationToken cancellationToken)
    {
        if (!await client.BucketExistsAsync(new BucketExistsArgs().WithBucket(bucket), cancellationToken))
        {
            await client.MakeBucketAsync(new MakeBucketArgs().WithBucket(bucket), cancellationToken);
        }
    }

    static bool MayHaveStartedMultipartUpload(long objectSize)
        => objectSize < 0 || objectSize >= MultipartCleanupThresholdBytes;

    async Task TryRemoveIncompleteUploadAsync(IMinioClient client, string bucket, string key)
    {
        try
        {
            using var timeout = new CancellationTokenSource(CleanupTimeout);
            await client.RemoveIncompleteUploadAsync(
                new RemoveIncompleteUploadArgs().WithBucket(bucket).WithObject(key), timeout.Token);
        }
        catch (Exception)
        {
            // The write already failed; a cleanup failure must not replace or delay that result beyond this attempt.
        }
    }

    async ValueTask<MotteResult<Stream>> DownloadAsync(string url, CancellationToken cancellationToken)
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
                return MotteBlobResults.Unavailable<Stream>($"MinIO answered HTTP {status} for a presigned read.");
            }

            var content = await response.Content.ReadAsStreamAsync(cancellationToken);
            var owned = new ResponseOwningStream(response, content);
            response = null;
            return MotteResult<Stream>.Success(owned);
        }
        catch (Exception exception)
        {
            response?.Dispose();
            return MapFailure<Stream>(exception, cancellationToken, "The MinIO presigned read failed.");
        }
    }

    string? ResolveBucket(string container)
        => MotteMinioBlobNaming.ResolveBucket(_options, container);

    static MotteResult<T> InvalidContainer<T>(string container) where T : notnull
        => MotteBlobResults.Failure<T>(
            MotteBlobErrorCodes.InvalidContainer,
            $"Container '{container}' cannot be used as a MinIO bucket name; configure Motte:BlobStoring:Minio:BucketName.");

    static long TryGetLength(Stream source)
    {
        try
        {
            return source.Length - source.Position;
        }
        catch (Exception exception) when (exception is NotSupportedException or ObjectDisposedException)
        {
            return -1;
        }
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
