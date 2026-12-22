namespace Motte.AspNetCore.Crypto;

/// <summary>Response payload of <c>POST /api/crypto/session</c>.</summary>
public sealed class CryptoSessionDto
{
    /// <summary>Gets or sets the session key identifier.</summary>
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC expiry instant.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}
