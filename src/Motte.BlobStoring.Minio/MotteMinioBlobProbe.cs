using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;
using Motte.Conventions;
using Motte.Health;
using Motte.Results;

namespace Motte.BlobStoring.Minio;

/// <summary>Proves the configured MinIO endpoint reaches the bucket this provider serves.</summary>
/// <remarks>
/// Registered explicitly by <see cref="MotteBlobStoringMinioModule"/>; the endpoint and credentials stay out
/// of the returned error. Only the default <see cref="MotteBlobEndpointKind.Default"/> endpoint is probed;
/// <see cref="MotteBlobEndpointKind.Public"/> and <see cref="MotteBlobEndpointKind.Intranet"/> are client-facing
/// addresses and may not be reachable from the server. When no bucket can be derived from configuration or
/// declared containers the probe reports ready without making a request.
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteMinioBlobProbe(
    IOptions<MotteMinioBlobOptions> options,
    IOptions<MotteBlobStoringOptions> blobOptions,
    IMotteMinioClientFactory clientFactory) : IMotteDependencyProbe
{
    /// <inheritdoc />
    public string Name => "blob-minio";

    /// <inheritdoc />
    public async ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
    {
        var bucket = MotteMinioBlobNaming.PickProbeBucket(options.Value, blobOptions.Value);
        if (bucket is null)
        {
            return MotteResult.Success();
        }

        try
        {
            return await clientFactory.Create(MotteBlobEndpointKind.Default)
                .BucketExistsAsync(new BucketExistsArgs().WithBucket(bucket), cancellationToken)
                ? MotteResult.Success()
                : MotteResult.Failure(new MotteError("Health.MinioUnavailable", "The MinIO bucket did not answer."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return MotteResult.Failure(new MotteError("Health.MinioUnavailable", "The MinIO bucket did not answer."));
        }
    }
}
