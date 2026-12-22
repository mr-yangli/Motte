namespace Motte.AspNetCore.Crypto;

/// <summary>RSA-OAEP(SHA-256) key operations for session negotiation and password fields.</summary>
public interface IRsaCryptoProvider
{
    /// <summary>Gets the public key in PEM (SPKI) format.</summary>
    ValueTask<string> GetPublicKeyPemAsync(CancellationToken cancellationToken = default);

    /// <summary>Decrypts an RSA-OAEP(SHA-256) base64 ciphertext containing a session key.</summary>
    ValueTask<byte[]> DecryptSessionKeyAsync(string encryptedKeyBase64, CancellationToken cancellationToken = default);

    /// <summary>Decrypts arbitrary RSA-OAEP(SHA-256) base64 ciphertext.</summary>
    ValueTask<byte[]> DecryptAsync(string ciphertextBase64, CancellationToken cancellationToken = default);
}
