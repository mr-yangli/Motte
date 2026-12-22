using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Motte.AspNetCore.Http;
using Motte.Caching;
using Motte.Security;

namespace Motte.AspNetCore.Crypto;

/// <summary>Creates and retrieves user-bound AES session keys.</summary>
public interface ICryptoSessionService
{
    /// <summary>Unwraps the client's RSA-encrypted AES key and stores a session.</summary>
    ValueTask<CryptoSessionResult> CreateSessionAsync(string encryptedKeyBase64, CancellationToken cancellationToken = default);

    /// <summary>Returns the AES key for a session owned by the current user, or null.</summary>
    ValueTask<byte[]?> GetSessionKeyAsync(string keyId, CancellationToken cancellationToken = default);
}
