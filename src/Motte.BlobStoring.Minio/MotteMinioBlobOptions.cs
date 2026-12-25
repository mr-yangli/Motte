namespace Motte.BlobStoring.Minio;

/// <summary>Settings for the MinIO provider, read from <c>Motte:BlobStoring:Minio</c>.</summary>
public sealed class MotteMinioBlobOptions
{
    /// <summary>Configuration section this type is bound from.</summary>
    public const string SectionName = "Motte:BlobStoring:Minio";

    /// <summary>Provider name containers use to select this provider.</summary>
    public const string ProviderName = "minio";

    /// <summary>MinIO endpoint as <c>host:port</c> or an absolute http/https URL; used for server-side operations and default read URLs.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Optional endpoint returned when a caller asks for <see cref="MotteBlobEndpointKind.Public"/> read URLs.</summary>
    public string? PublicEndpoint { get; set; }

    /// <summary>Optional endpoint returned when a caller asks for <see cref="MotteBlobEndpointKind.Intranet"/> read URLs.</summary>
    public string? IntranetEndpoint { get; set; }

    /// <summary>Access key used for server-side requests and presigned URLs.</summary>
    public string? AccessKey { get; set; }

    /// <summary>Secret key paired with <see cref="AccessKey"/>.</summary>
    public string? SecretKey { get; set; }

    /// <summary>Whether requests use HTTPS when <see cref="Endpoint"/> has no scheme; an https URL always enables it and an http URL conflicts with this flag.</summary>
    public bool WithSSL { get; set; }

    /// <summary>Optional region; when empty the SDK uses its default lookup.</summary>
    public string? Region { get; set; }

    /// <summary>
    /// Bucket all containers served by this provider share. When empty each logical container is its own bucket;
    /// the generated key still starts with the container name either way.
    /// </summary>
    public string? BucketName { get; set; }

    /// <summary>Whether a missing bucket is created on the first write. Off by default so a typo never creates a bucket.</summary>
    public bool CreateBucketIfNotExists { get; set; }

    /// <summary>Throws when a value cannot be used to build a MinIO client.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Endpoint))
        {
            throw new ArgumentException("Motte:BlobStoring:Minio:Endpoint is required.", nameof(Endpoint));
        }

        if (!MotteMinioBlobNaming.TryParseEndpoint(Endpoint, WithSSL, out _, out _))
        {
            throw new ArgumentException(
                "Motte:BlobStoring:Minio:Endpoint must be a host:port pair or an absolute http/https URL without a path; WithSSL cannot be combined with an http URL.",
                nameof(Endpoint));
        }

        ValidateOptionalEndpoint(PublicEndpoint, nameof(PublicEndpoint));
        ValidateOptionalEndpoint(IntranetEndpoint, nameof(IntranetEndpoint));

        if (string.IsNullOrWhiteSpace(AccessKey))
        {
            throw new ArgumentException("Motte:BlobStoring:Minio:AccessKey is required.", nameof(AccessKey));
        }

        if (string.IsNullOrWhiteSpace(SecretKey))
        {
            throw new ArgumentException("Motte:BlobStoring:Minio:SecretKey is required.", nameof(SecretKey));
        }

        if (!string.IsNullOrWhiteSpace(BucketName) && !MotteMinioBlobNaming.IsValidBucketName(BucketName.Trim()))
        {
            throw new ArgumentException(
                "Motte:BlobStoring:Minio:BucketName must be 3-63 lowercase letters, digits, dots or hyphens and start and end with a letter or digit.",
                nameof(BucketName));
        }
    }

    void ValidateOptionalEndpoint(string? endpoint, string propertyName)
    {
        if (!string.IsNullOrWhiteSpace(endpoint) && !MotteMinioBlobNaming.TryParseEndpoint(endpoint, WithSSL, out _, out _))
        {
            throw new ArgumentException(
                $"Motte:BlobStoring:Minio:{propertyName} must be a host:port pair or an absolute http/https URL without a path; WithSSL cannot be combined with an http URL.",
                propertyName);
        }
    }
}
