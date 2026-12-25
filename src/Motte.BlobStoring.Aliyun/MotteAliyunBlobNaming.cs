using System.Net;

namespace Motte.BlobStoring.Aliyun;

/// <summary>OSS bucket naming rules, kept separate so validation and per-operation checks agree.</summary>
static class MotteAliyunBlobNaming
{
    public static string NormalizeEndpoint(string endpoint)
    {
        var trimmed = endpoint.Trim();
        return trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed;
    }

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
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '-')
            {
                return false;
            }
        }

        return !name.Contains("--", StringComparison.Ordinal)
            && !IPAddress.TryParse(name, out _);
    }

    public static string? ResolveBucket(MotteAliyunBlobOptions options, string container)
    {
        var bucket = string.IsNullOrWhiteSpace(options.BucketName) ? container : options.BucketName.Trim();
        return IsValidBucketName(bucket) ? bucket : null;
    }

    public static string? PickProbeBucket(MotteAliyunBlobOptions options, MotteBlobStoringOptions blobOptions)
    {
        if (!string.IsNullOrWhiteSpace(options.BucketName))
        {
            return IsValidBucketName(options.BucketName.Trim()) ? options.BucketName.Trim() : null;
        }

        foreach (var container in blobOptions.Containers)
        {
            var provider = container.Provider ?? blobOptions.DefaultProvider;
            if (string.Equals(provider, MotteAliyunBlobOptions.ProviderName, StringComparison.Ordinal)
                && IsValidBucketName(container.Name))
            {
                return container.Name;
            }
        }

        return null;
    }
}
