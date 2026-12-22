namespace Motte.AspNetCore.Crypto;

/// <summary>Result of negotiating a session key.</summary>
/// <param name="KeyId">Identifier sent in <c>X-Crypto-Key</c>.</param>
/// <param name="ExpiresAt">Expiry instant of the session key.</param>
public sealed record CryptoSessionResult(string KeyId, DateTimeOffset ExpiresAt);
