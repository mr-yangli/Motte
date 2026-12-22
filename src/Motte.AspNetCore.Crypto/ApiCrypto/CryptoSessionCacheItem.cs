namespace Motte.AspNetCore.Crypto;

/// <summary>Cached AES session key bound to its owning user.</summary>
public sealed class CryptoSessionCacheItem
{
    /// <summary>Gets or sets the owning subject identifier.</summary>
    public string? UserId { get; set; }

    /// <summary>Gets or sets the raw 32-byte AES key.</summary>
    public byte[] Key { get; set; } = [];
}
