namespace Motte.Sms;

/// <summary>One template message to one phone number.</summary>
/// <remarks>
/// Values are validated by <see cref="MotteSmsValidation"/> before reaching a provider. Phone numbers,
/// verification codes and template parameters are sensitive: do not log the message object or store
/// verification codes in plaintext beyond their short validity window.
/// </remarks>
public sealed record MotteSmsMessage
{
    /// <summary>Single target number: optional leading <c>+</c> followed by 6 to 20 ASCII digits.</summary>
    public required string PhoneNumber { get; init; }

    /// <summary>Provider template identifier, for example Aliyun's <c>SMS_123456789</c>.</summary>
    public required string TemplateCode { get; init; }

    /// <summary>Template variable values; the provider serializes them as required by its template format.</summary>
    public IReadOnlyDictionary<string, string> TemplateParameters { get; init; } = EmptyParameters;

    /// <summary>Business purpose used by application consent, expiry and rate-limit policies.</summary>
    public required MotteSmsPurpose Purpose { get; init; }

    /// <summary>
    /// Stable key for one logical send, reused across retries. Forwarded to the provider when it has a
    /// reference field (Aliyun's <c>OutId</c>); providers do not guarantee deduplication.
    /// </summary>
    public string? IdempotencyKey { get; init; }

    /// <summary>Optional trace correlation id; used as the provider reference when no idempotency key is set.</summary>
    public string? CorrelationId { get; init; }

    internal static readonly IReadOnlyDictionary<string, string> EmptyParameters =
        new Dictionary<string, string>(StringComparer.Ordinal);
}
