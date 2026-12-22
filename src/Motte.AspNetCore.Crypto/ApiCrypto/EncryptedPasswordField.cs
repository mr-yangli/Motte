namespace Motte.AspNetCore.Crypto;

/// <summary>Wire format for RSA-encrypted password fields: <c>enc:v1:&lt;keyVersion&gt;:&lt;base64&gt;</c>.</summary>
public static class EncryptedPasswordField
{
    /// <summary>Prefix including format version.</summary>
    public const string Prefix = "enc:v1:";

    /// <summary>Wraps an RSA ciphertext with the version prefix.</summary>
    public static string Wrap(string keyVersion, string encryptedBase64)
        => $"{Prefix}{keyVersion}:{encryptedBase64}";

    /// <summary>Returns whether the value carries the encrypted-field prefix.</summary>
    public static bool IsWrapped(string? value)
        => value is not null && value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Splits a wrapped value into key version and ciphertext; false when malformed.</summary>
    public static bool TryUnwrap(string? value, out string keyVersion, out string encryptedBase64)
    {
        keyVersion = string.Empty;
        encryptedBase64 = string.Empty;
        if (!IsWrapped(value))
        {
            return false;
        }

        var rest = value![Prefix.Length..];
        var separator = rest.IndexOf(':');
        if (separator <= 0 || separator == rest.Length - 1)
        {
            return false;
        }

        keyVersion = rest[..separator];
        encryptedBase64 = rest[(separator + 1)..];
        return true;
    }
}
