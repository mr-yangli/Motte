namespace Motte.AspNetCore.Crypto;

/// <summary>Narrows the encryption direction of an endpoint when API crypto is enabled.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class MotteEncryptAttribute : Attribute
{
    /// <summary>Gets or sets the encryption direction.</summary>
    public CryptoMode Mode { get; set; } = CryptoMode.Both;
}
