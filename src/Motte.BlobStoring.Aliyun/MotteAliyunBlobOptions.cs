namespace Motte.BlobStoring.Aliyun;

/// <summary>Settings for the Aliyun OSS provider, read from <c>Motte:BlobStoring:Aliyun</c>.</summary>
public sealed class MotteAliyunBlobOptions
{
    /// <summary>Configuration section this type is bound from.</summary>
    public const string SectionName = "Motte:BlobStoring:Aliyun";

    /// <summary>Provider name containers use to select this provider.</summary>
    public const string ProviderName = "aliyun";

    /// <summary>OSS endpoint, for example <c>https://oss-cn-hangzhou.aliyuncs.com</c> or the bare host form; a bare host is treated as HTTPS.</summary>
    public string? Endpoint { get; set; }

    /// <summary>
    /// Whether <see cref="Endpoint"/> is a CNAME domain bound to the bucket. When on, request and presigned URLs
    /// omit the bucket subdomain (maps to <c>ClientConfiguration.IsCname</c>).
    /// </summary>
    public bool UseCname { get; set; }

    /// <summary>AccessKey ID used directly, or to call STS when <see cref="UseSecurityTokenService"/> is on.</summary>
    public string? AccessKeyId { get; set; }

    /// <summary>AccessKey secret paired with <see cref="AccessKeyId"/>.</summary>
    public string? AccessKeySecret { get; set; }

    /// <summary>
    /// Bucket all containers served by this provider share. When empty each logical container is its own bucket;
    /// the generated key still starts with the container name either way.
    /// </summary>
    public string? BucketName { get; set; }

    /// <summary>Whether a missing bucket is created on the first write. Off by default so a typo never creates a bucket.</summary>
    public bool CreateBucketIfNotExists { get; set; }

    /// <summary>Whether requests use short-lived credentials obtained through STS AssumeRole.</summary>
    public bool UseSecurityTokenService { get; set; }

    /// <summary>Region STS calls run in; required when <see cref="UseSecurityTokenService"/> is on.</summary>
    public string? RegionId { get; set; }

    /// <summary>Role ARN STS assumes; required when <see cref="UseSecurityTokenService"/> is on.</summary>
    public string? RoleArn { get; set; }

    /// <summary>Session name STS records; required when <see cref="UseSecurityTokenService"/> is on.</summary>
    public string? RoleSessionName { get; set; }

    /// <summary>Lifetime of the temporary credentials in seconds, between 900 and 3600.</summary>
    public int DurationSeconds { get; set; } = 3600;

    /// <summary>Optional inline policy that narrows the assumed role's permissions.</summary>
    public string? Policy { get; set; }

    /// <summary>Throws when a value cannot be used to build an OSS client.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Endpoint))
        {
            throw new ArgumentException("Motte:BlobStoring:Aliyun:Endpoint is required.", nameof(Endpoint));
        }

        var endpoint = MotteAliyunBlobNaming.NormalizeEndpoint(Endpoint);
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("Motte:BlobStoring:Aliyun:Endpoint must be a host or an absolute URL.", nameof(Endpoint));
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException("Motte:BlobStoring:Aliyun:Endpoint must use http or https.", nameof(Endpoint));
        }

        if (string.IsNullOrWhiteSpace(AccessKeyId))
        {
            throw new ArgumentException("Motte:BlobStoring:Aliyun:AccessKeyId is required.", nameof(AccessKeyId));
        }

        if (string.IsNullOrWhiteSpace(AccessKeySecret))
        {
            throw new ArgumentException("Motte:BlobStoring:Aliyun:AccessKeySecret is required.", nameof(AccessKeySecret));
        }

        if (!string.IsNullOrWhiteSpace(BucketName) && !MotteAliyunBlobNaming.IsValidBucketName(BucketName.Trim()))
        {
            throw new ArgumentException(
                "Motte:BlobStoring:Aliyun:BucketName must be 3-63 lowercase letters, digits or hyphens and start and end with a letter or digit.",
                nameof(BucketName));
        }

        if (UseCname && string.IsNullOrWhiteSpace(BucketName))
        {
            throw new ArgumentException(
                "Motte:BlobStoring:Aliyun:BucketName is required when UseCname is enabled because a CNAME domain maps to one bucket.",
                nameof(BucketName));
        }

        if (UseCname && CreateBucketIfNotExists)
        {
            throw new ArgumentException(
                "Motte:BlobStoring:Aliyun:UseCname requires an existing bucket and cannot be combined with CreateBucketIfNotExists.",
                nameof(CreateBucketIfNotExists));
        }

        if (UseSecurityTokenService)
        {
            if (string.IsNullOrWhiteSpace(RegionId))
            {
                throw new ArgumentException("Motte:BlobStoring:Aliyun:RegionId is required when UseSecurityTokenService is enabled.", nameof(RegionId));
            }

            if (string.IsNullOrWhiteSpace(RoleArn))
            {
                throw new ArgumentException("Motte:BlobStoring:Aliyun:RoleArn is required when UseSecurityTokenService is enabled.", nameof(RoleArn));
            }

            if (string.IsNullOrWhiteSpace(RoleSessionName))
            {
                throw new ArgumentException("Motte:BlobStoring:Aliyun:RoleSessionName is required when UseSecurityTokenService is enabled.", nameof(RoleSessionName));
            }

            if (DurationSeconds is < 900 or > 3600)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(DurationSeconds), DurationSeconds, "Motte:BlobStoring:Aliyun:DurationSeconds must be between 900 and 3600.");
            }
        }
    }
}
