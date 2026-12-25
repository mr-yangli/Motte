using Microsoft.Extensions.Options;
using Motte.Conventions;
using Motte.Health;
using Motte.Results;

namespace Motte.BlobStoring.Aliyun;

/// <summary>Proves the configured OSS endpoint reaches the bucket this provider serves.</summary>
/// <remarks>
/// Registered explicitly by <see cref="MotteBlobStoringAliyunModule"/>; the endpoint and credentials stay out
/// of the returned error. When no bucket can be derived from configuration or declared containers the probe
/// reports ready without making a request.
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteAliyunBlobProbe(
    IOptions<MotteAliyunBlobOptions> options,
    IOptions<MotteBlobStoringOptions> blobOptions,
    IMotteAliyunOssClientFactory clientFactory) : IMotteDependencyProbe
{
    /// <inheritdoc />
    public string Name => "blob-aliyun";

    /// <inheritdoc />
    public ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
    {
        var bucket = MotteAliyunBlobNaming.PickProbeBucket(options.Value, blobOptions.Value);
        if (bucket is null)
        {
            return ValueTask.FromResult(MotteResult.Success());
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(clientFactory.Create().DoesBucketExist(bucket)
                ? MotteResult.Success()
                : MotteResult.Failure(new MotteError("Health.AliyunOssUnavailable", "The OSS bucket did not answer.")));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return ValueTask.FromResult(MotteResult.Failure(
                new MotteError("Health.AliyunOssUnavailable", "The OSS bucket did not answer.")));
        }
    }
}
