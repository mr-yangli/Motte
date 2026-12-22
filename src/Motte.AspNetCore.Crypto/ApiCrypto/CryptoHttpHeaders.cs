namespace Motte.AspNetCore.Crypto;

/// <summary>HTTP header names used by the negotiated API crypto protocol.</summary>
public static class CryptoHttpHeaders
{
    /// <summary>Request header carrying the negotiated session key identifier.</summary>
    public const string KeyId = "X-Crypto-Key";

    /// <summary>Request header carrying the Unix timestamp in seconds.</summary>
    public const string Timestamp = "X-Crypto-Timestamp";

    /// <summary>Response header marking an encrypted body.</summary>
    public const string Encrypted = "X-Encrypted";
}
