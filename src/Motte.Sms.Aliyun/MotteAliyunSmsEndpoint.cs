namespace Motte.Sms.Aliyun;

/// <summary>Normalizes the configured Aliyun SMS endpoint into the host-and-port form the SDK expects.</summary>
static class MotteAliyunSmsEndpoint
{
    public static string Parse(string endpoint)
    {
        var trimmed = endpoint.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("The endpoint is empty.", nameof(endpoint));
        }

        var candidate = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("The endpoint is not an absolute host or URL.", nameof(endpoint));
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The Aliyun SMS endpoint must use HTTPS.", nameof(endpoint));
        }

        if (uri.UserInfo.Length > 0
            || uri.AbsolutePath is not ("" or "/")
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException("The endpoint must not contain credentials, a path, a query, or a fragment.", nameof(endpoint));
        }

        if (uri.IsDefaultPort)
        {
            return uri.Host;
        }

        var host = uri.Host.Contains(':') && !uri.Host.StartsWith('[') ? $"[{uri.Host}]" : uri.Host;
        return $"{host}:{uri.Port}";
    }
}
