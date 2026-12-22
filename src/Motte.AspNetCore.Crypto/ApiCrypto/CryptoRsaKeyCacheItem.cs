namespace Motte.AspNetCore.Crypto;

/// <summary>Cache entry holding the shared RSA key pair used when no PEM keys are configured.</summary>
public sealed class CryptoRsaKeyCacheItem
{
    /// <summary>Gets or sets the public key PEM.</summary>
    public string PublicKeyPem { get; set; } = string.Empty;

    /// <summary>Gets or sets the private key PEM.</summary>
    public string PrivateKeyPem { get; set; } = string.Empty;
}
