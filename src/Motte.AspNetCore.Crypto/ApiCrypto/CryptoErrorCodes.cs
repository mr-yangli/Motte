namespace Motte.AspNetCore.Crypto;

/// <summary>Stable error codes emitted by the negotiated API crypto protocol.</summary>
public static class CryptoErrorCodes
{
    /// <summary>A plaintext JSON request was rejected while encryption is enabled.</summary>
    public const string PlaintextRejected = "CRYPTO:010001";

    /// <summary>The request timestamp is missing or outside the allowed skew.</summary>
    public const string TimestampSkew = "CRYPTO:010002";

    /// <summary>The session key is missing, expired, or owned by another user.</summary>
    public const string KeyExpired = "CRYPTO:010003";

    /// <summary>The encrypted request or password field could not be decrypted.</summary>
    public const string DecryptFailed = "CRYPTO:010004";
}
