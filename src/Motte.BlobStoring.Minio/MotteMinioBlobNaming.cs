namespace Motte.BlobStoring.Minio;

/// <summary>Bucket resolution and endpoint parsing shared by the provider, its module and its readiness probe.</summary>
static class MotteMinioBlobNaming
{
    public static bool TryParseEndpoint(string? endpoint, bool withSsl, out string hostPort, out bool useSsl)
    {
        hostPort = string.Empty;
        useSsl = withSsl;
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return false;
        }

        var trimmed = endpoint.Trim();
        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")
                || string.IsNullOrWhiteSpace(uri.Host)
                || (uri.AbsolutePath is not ("" or "/"))
                || !string.IsNullOrEmpty(uri.Query)
                || !string.IsNullOrEmpty(uri.Fragment)
                || !string.IsNullOrEmpty(uri.UserInfo))
            {
                return false;
            }

            if (uri.Scheme == "http" && withSsl)
            {
                return false;
            }

            hostPort = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
            useSsl = uri.Scheme == "https";
            return true;
        }

        if (!Uri.TryCreate("http://" + trimmed, UriKind.Absolute, out var bare)
            || string.IsNullOrWhiteSpace(bare.Host)
            || (bare.AbsolutePath is not ("" or "/"))
            || !string.IsNullOrEmpty(bare.Query)
            || !string.IsNullOrEmpty(bare.Fragment)
            || !string.IsNullOrEmpty(bare.UserInfo))
        {
            return false;
        }

        hostPort = trimmed;
        return true;
    }

    public static (string HostPort, bool UseSsl) ParseEndpoint(string endpoint, bool withSsl)
        => TryParseEndpoint(endpoint, withSsl, out var hostPort, out var useSsl)
            ? (hostPort, useSsl)
            : throw new ArgumentException(
                "Motte:BlobStoring:Minio:Endpoint must be host:port or an absolute http/https URL without a path.", nameof(endpoint));

    public static string? ResolveEndpoint(MotteMinioBlobOptions options, MotteBlobEndpointKind endpoint)
        => endpoint switch
        {
            MotteBlobEndpointKind.Default => options.Endpoint,
            MotteBlobEndpointKind.Public => options.PublicEndpoint,
            MotteBlobEndpointKind.Intranet => options.IntranetEndpoint,
            _ => null,
        };

    public static bool IsValidBucketName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length is < 3 or > 63)
        {
            return false;
        }

        if (!char.IsAsciiLetterOrDigit(name[0]) || !char.IsAsciiLetterOrDigit(name[^1]))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character is not ('.' or '-'))
            {
                return false;
            }
        }

        if (name.Contains("..", StringComparison.Ordinal) || name.Contains(".-", StringComparison.Ordinal)
            || name.Contains("-.", StringComparison.Ordinal))
        {
            return false;
        }

        return !System.Net.IPAddress.TryParse(name, out _);
    }

    public static string? ResolveBucket(MotteMinioBlobOptions options, string container)
    {
        var bucket = string.IsNullOrWhiteSpace(options.BucketName) ? container : options.BucketName.Trim();
        return IsValidBucketName(bucket) ? bucket : null;
    }

    public static string? PickProbeBucket(MotteMinioBlobOptions options, MotteBlobStoringOptions blobOptions)
    {
        if (!string.IsNullOrWhiteSpace(options.BucketName))
        {
            return IsValidBucketName(options.BucketName.Trim()) ? options.BucketName.Trim() : null;
        }

        foreach (var container in blobOptions.Containers)
        {
            var provider = container.Provider ?? blobOptions.DefaultProvider;
            if (string.Equals(provider, MotteMinioBlobOptions.ProviderName, StringComparison.Ordinal)
                && IsValidBucketName(container.Name))
            {
                return container.Name;
            }
        }

        return null;
    }
}
