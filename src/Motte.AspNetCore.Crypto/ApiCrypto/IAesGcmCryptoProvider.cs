namespace Motte.AspNetCore.Crypto;

/// <summary>AES-256-GCM payload encryption with a 12-byte nonce and 16-byte tag.</summary>
public interface IAesGcmCryptoProvider
{
    /// <summary>Encrypts plaintext into <c>nonce || ciphertext || tag</c>.</summary>
    byte[] Encrypt(byte[] key, byte[] plaintext);

    /// <summary>Decrypts payload in <c>nonce || ciphertext || tag</c> form.</summary>
    byte[] Decrypt(byte[] key, byte[] payload);

    /// <summary>Generates a random 256-bit key.</summary>
    byte[] GenerateKey();
}
