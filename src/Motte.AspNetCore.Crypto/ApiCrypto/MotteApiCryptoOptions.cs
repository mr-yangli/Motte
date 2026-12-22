namespace Motte.AspNetCore.Crypto;

/// <summary>Configuration for the negotiated API crypto protocol (section <c>Motte:ApiCrypto</c>).</summary>
public sealed class MotteApiCryptoOptions
{
    /// <summary>Configuration section this type is bound from.</summary>
    public const string SectionName = "Motte:ApiCrypto";

    /// <summary>Whether body and response encryption is enabled.</summary>
    public bool Enable { get; set; }

    /// <summary>Optional RSA public key PEM (SPKI). When omitted or paired with <see cref="RsaPrivateKey"/>, keys are loaded from cache or generated.</summary>
    public string? RsaPublicKey { get; set; }

    /// <summary>Optional RSA private key PEM (PKCS#8).</summary>
    public string? RsaPrivateKey { get; set; }

    /// <summary>Key version advertised to clients for public-key rotation.</summary>
    public string KeyVersion { get; set; } = "1";

    /// <summary>Lifetime of a negotiated AES session key in minutes.</summary>
    public int SessionKeyTtlMinutes { get; set; } = 120;

    /// <summary>Allowed request timestamp skew in seconds.</summary>
    public int TimestampToleranceSeconds { get; set; } = 300;

    /// <summary>Maximum response body size that may be buffered and encrypted.</summary>
    public long MaxBufferBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>Whether login password fields must be wrapped as RSA-OAEP ciphertext when encryption is enabled.</summary>
    public bool RequireEncryptedPassword { get; set; } = true;

    /// <summary>Paths whose request and response are exempt from body encryption.</summary>
    public List<string> CryptoExcludedPaths { get; set; } =
    [
        "/api/crypto",
        "/api/auth",
        "/health",
        "/alive",
        "/openapi",
        "/scalar",
        "/signalr-hubs",
    ];

    /// <summary>Paths on which wrapped password fields are unwrapped before model binding.</summary>
    public List<string> PasswordCryptoPaths { get; set; } = ["/api/auth/login"];
}
