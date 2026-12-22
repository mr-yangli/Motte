using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Motte.AspNetCore.Http;
using Motte.Caching;
using Motte.Security;

namespace Motte.AspNetCore.Crypto;

/// <inheritdoc />
internal sealed class CryptoSessionService(
    IRsaCryptoProvider rsaCryptoProvider,
    IMotteCache cache,
    ICurrentUser currentUser,
    IOptions<MotteApiCryptoOptions> options,
    TimeProvider timeProvider) : ICryptoSessionService
{
    private const int AesKeySize = 32;
    private const string SessionKeyPrefix = "motte:api-crypto:session:";
    private readonly MotteApiCryptoOptions _options = options.Value;

    /// <inheritdoc />
    public async ValueTask<CryptoSessionResult> CreateSessionAsync(
        string encryptedKeyBase64,
        CancellationToken cancellationToken = default)
    {
        byte[] rawKey;
        try
        {
            rawKey = await rsaCryptoProvider.DecryptSessionKeyAsync(encryptedKeyBase64, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException)
        {
            throw new MotteHttpException(
                StatusCodes.Status400BadRequest,
                CryptoErrorCodes.DecryptFailed,
                "Invalid encrypted session key.");
        }

        if (rawKey.Length != AesKeySize)
        {
            throw new MotteHttpException(
                StatusCodes.Status400BadRequest,
                CryptoErrorCodes.DecryptFailed,
                "Session key must be a 256-bit AES key.");
        }

        var userId = currentUser.Id;
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new MotteHttpException(
                StatusCodes.Status401Unauthorized,
                CryptoErrorCodes.KeyExpired,
                "Session key negotiation requires an authenticated user.");
        }

        var keyId = Guid.NewGuid().ToString("N");
        var expiresAt = timeProvider.GetUtcNow().AddMinutes(_options.SessionKeyTtlMinutes);
        await cache.SetAsync(
            SessionKeyPrefix + keyId,
            new CryptoSessionCacheItem { UserId = userId, Key = rawKey },
            TimeSpan.FromMinutes(_options.SessionKeyTtlMinutes),
            cancellationToken).ConfigureAwait(false);
        return new CryptoSessionResult(keyId, expiresAt);
    }

    /// <inheritdoc />
    public async ValueTask<byte[]?> GetSessionKeyAsync(
        string keyId,
        CancellationToken cancellationToken = default)
    {
        var userId = currentUser.Id;
        if (string.IsNullOrWhiteSpace(keyId) || string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        var entry = await cache.GetAsync<CryptoSessionCacheItem>(
            SessionKeyPrefix + keyId,
            cancellationToken).ConfigureAwait(false);
        var item = entry?.Value;
        if (item is null || !string.Equals(item.UserId, userId, StringComparison.Ordinal))
        {
            return null;
        }

        return item.Key;
    }
}
