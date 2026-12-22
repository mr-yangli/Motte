namespace Motte.AspNetCore.Crypto;

/// <summary>Request payload of <c>POST /api/crypto/session</c>.</summary>
public sealed class CreateCryptoSessionInput
{
    /// <summary>Gets or sets the base64 RSA-OAEP(SHA-256) encrypted AES-256 key.</summary>
    public string EncryptedKey { get; set; } = string.Empty;
}
