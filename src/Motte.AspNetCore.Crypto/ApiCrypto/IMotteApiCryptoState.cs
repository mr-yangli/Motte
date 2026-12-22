namespace Motte.AspNetCore.Crypto;

/// <summary>Tracks whether negotiated API crypto is currently enabled.</summary>
public interface IMotteApiCryptoState
{
    /// <summary>Returns whether encryption is enabled for the current host.</summary>
    ValueTask<bool> IsEnabledAsync(CancellationToken cancellationToken = default);
}
