namespace Motte.AspNetCore.Crypto;

/// <summary>Response payload of <c>GET /api/crypto/public-key</c>.</summary>
public sealed class CryptoPublicKeyDto
{
    /// <summary>Gets or sets the RSA public key PEM.</summary>
    public string PublicKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the public-key version.</summary>
    public string KeyVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets whether API encryption is enabled.</summary>
    public bool Enabled { get; set; }
}
