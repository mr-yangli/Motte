using System.Security.Cryptography;

namespace Motte.AspNetCore.Crypto;

/// <inheritdoc />
public sealed class MotteAesGcmCryptoProvider : IAesGcmCryptoProvider
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <inheritdoc />
    public byte[] Encrypt(byte[] key, byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(plaintext);

        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var payload = new byte[NonceSize + plaintext.Length + TagSize];
        using var aes = new AesGcm(key.AsSpan(), TagSize);
        aes.Encrypt(
            nonce,
            plaintext,
            payload.AsSpan(NonceSize, plaintext.Length),
            payload.AsSpan(NonceSize + plaintext.Length, TagSize));
        nonce.CopyTo(payload, 0);
        return payload;
    }

    /// <inheritdoc />
    public byte[] Decrypt(byte[] key, byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("Invalid AES-GCM payload length.");
        }

        var plaintext = new byte[payload.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key.AsSpan(), TagSize);
        aes.Decrypt(
            payload.AsSpan(0, NonceSize),
            payload.AsSpan(NonceSize, plaintext.Length),
            payload.AsSpan(NonceSize + plaintext.Length, TagSize),
            plaintext);
        return plaintext;
    }

    /// <inheritdoc />
    public byte[] GenerateKey() => RandomNumberGenerator.GetBytes(32);
}
