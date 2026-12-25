namespace Motte.Sms.Aliyun;

/// <summary>Settings for the Aliyun SMS provider, read from <c>Motte:Sms:Aliyun</c>.</summary>
public sealed class MotteAliyunSmsOptions
{
    /// <summary>Configuration section this type is bound from.</summary>
    public const string SectionName = "Motte:Sms:Aliyun";

    /// <summary>Provider name reported by the sender and stored with send results.</summary>
    public const string ProviderName = "aliyun";

    /// <summary>Aliyun SMS API host used when <see cref="Endpoint"/> is left at its default.</summary>
    public const string DefaultEndpoint = "dysmsapi.aliyuncs.com";

    /// <summary>Aliyun SMS API host or absolute HTTPS URL; a bare host is treated as HTTPS.</summary>
    public string Endpoint { get; set; } = DefaultEndpoint;

    /// <summary>AccessKey ID used to sign Aliyun SMS API requests.</summary>
    public string? AccessKeyId { get; set; }

    /// <summary>AccessKey secret paired with <see cref="AccessKeyId"/>.</summary>
    public string? AccessKeySecret { get; set; }

    /// <summary>Approved SMS signature sent with every message.</summary>
    public string? SignName { get; set; }

    /// <summary>Per-attempt response timeout in milliseconds, between 100 and 120000.</summary>
    public int ReadTimeoutMilliseconds { get; set; } = 10000;

    /// <summary>Per-attempt connection timeout in milliseconds, between 100 and 120000.</summary>
    public int ConnectTimeoutMilliseconds { get; set; } = 5000;

    /// <summary>Maximum attempts for one send or receipt query, between 1 and 5; 1 disables retries.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>
    /// Base delay in milliseconds before the second attempt; later attempts double it, capped at 10 seconds.
    /// Between 0 and 10000; 0 makes retries immediate.
    /// </summary>
    public int RetryBackoffMilliseconds { get; set; } = 200;

    /// <summary>
    /// Optional phone number used by the readiness probe for a read-only receipt query. When unset, the probe
    /// reports ready without making a request.
    /// </summary>
    public string? ProbePhoneNumber { get; set; }

    /// <summary>Throws when a value cannot be used to build an Aliyun SMS client.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Endpoint))
        {
            throw new ArgumentException("Motte:Sms:Aliyun:Endpoint is required.", nameof(Endpoint));
        }

        try
        {
            _ = MotteAliyunSmsEndpoint.Parse(Endpoint);
        }
        catch (ArgumentException exception)
        {
            throw new ArgumentException(
                "Motte:Sms:Aliyun:Endpoint must be an HTTPS host or absolute HTTPS URL without a path or query.",
                nameof(Endpoint),
                exception);
        }

        if (string.IsNullOrWhiteSpace(AccessKeyId))
        {
            throw new ArgumentException("Motte:Sms:Aliyun:AccessKeyId is required.", nameof(AccessKeyId));
        }

        if (string.IsNullOrWhiteSpace(AccessKeySecret))
        {
            throw new ArgumentException("Motte:Sms:Aliyun:AccessKeySecret is required.", nameof(AccessKeySecret));
        }

        if (string.IsNullOrWhiteSpace(SignName) || SignName.Trim().Length > 128)
        {
            throw new ArgumentException("Motte:Sms:Aliyun:SignName is required and must not exceed 128 characters.", nameof(SignName));
        }

        ValidateTimeout(ReadTimeoutMilliseconds, nameof(ReadTimeoutMilliseconds));
        ValidateTimeout(ConnectTimeoutMilliseconds, nameof(ConnectTimeoutMilliseconds));

        if (MaxAttempts is < 1 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxAttempts), MaxAttempts, "Motte:Sms:Aliyun:MaxAttempts must be between 1 and 5.");
        }

        if (RetryBackoffMilliseconds is < 0 or > 10000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(RetryBackoffMilliseconds),
                RetryBackoffMilliseconds,
                "Motte:Sms:Aliyun:RetryBackoffMilliseconds must be between 0 and 10000.");
        }

        if (!string.IsNullOrWhiteSpace(ProbePhoneNumber) && !MotteSmsValidation.IsValidPhoneNumber(ProbePhoneNumber))
        {
            throw new ArgumentException(
                "Motte:Sms:Aliyun:ProbePhoneNumber must be one number with an optional leading '+' and 6 to 20 digits.",
                nameof(ProbePhoneNumber));
        }
    }

    static void ValidateTimeout(int value, string name)
    {
        if (value is < 100 or > 120000)
        {
            throw new ArgumentOutOfRangeException(name, value, $"Motte:Sms:Aliyun:{name} must be between 100 and 120000 milliseconds.");
        }
    }
}
