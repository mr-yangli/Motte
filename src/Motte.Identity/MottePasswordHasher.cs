using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Motte.Conventions;

namespace Motte.Identity;

/// <inheritdoc />
[MotteRegisterServices(ServiceLifetime.Singleton)]
public sealed class MottePasswordHasher(
    IOptions<MotteIdentityOptions> options
)
    : IMottePasswordHasher
{
    const string Scheme = "pbkdf2-sha256";
    const int Version = 1;

    // The widest ranges Hash was ever allowed to produce, not the current ones: a row written under an
    // older, wider policy must stay verifiable.
    const int MinimumIterations = 1_000;
    const int MinimumSaltSize = 8;
    const int MaximumSaltSize = 64;
    const int MinimumKeySize = 16;
    const int MaximumKeySize = 64;
    static readonly char[] Separator = [';'];
    string? _dummyHash;

    /// <summary>
    /// A digest of a value nobody can present, produced with the same parameters as a real hash.
    /// </summary>
    /// <remarks>
    /// Credential endpoints verify against this when the account does not exist, so that "no such user"
    /// cannot be distinguished from "wrong password" by response time. Without it, an unknown name returns
    /// in milliseconds while a known one costs the full PBKDF2 work, which is an account list for anyone
    /// who can measure.
    /// </remarks>
    public string DummyHash => _dummyHash ??= Hash("motte-timing-equalization");

    /// <summary>Hashes a password with the configured version and iteration count, embedding both so an upgrade is detectable at verify time.</summary>
    public string Hash(
        string password
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var settings = options.Value;
        var salt = RandomNumberGenerator.GetBytes(settings.PasswordSaltSize);
        var digest = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            settings.PasswordIterations,
            System.Security.Cryptography.HashAlgorithmName.SHA256,
            settings.PasswordKeySize
        );
        try
        {
            return string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{Scheme};{Version};{settings.PasswordIterations};{Convert.ToBase64String(salt)};{Convert.ToBase64String(digest)}"
            );
        }
        finally
        {
            CryptographicOperations.ZeroMemory(digest);
        }
    }

    /// <summary>Checks a password against a stored digest, reporting whether the stored form should be upgraded. Comparison is constant-time over the digest.</summary>
    public MottePasswordVerifyResult Verify(
        string password,
        string storedHash
    )
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(storedHash))
        {
            return MottePasswordVerifyResult.Failure;
        }

        var segments = storedHash.Split(Separator);
        if (segments.Length != 5 || segments[0] != Scheme)
        {
            // A digest this code did not produce cannot be trusted as a verification result.
            return MottePasswordVerifyResult.Failure;
        }

        if (
            !int.TryParse(
                segments[1],
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var version
            )
            || version != Version
            || !int.TryParse(
                segments[2],
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var iterations
            )
            || iterations < 1
        )
        {
            return MottePasswordVerifyResult.Failure;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(segments[3]);
            expected = Convert.FromBase64String(segments[4]);
        }
        catch (FormatException)
        {
            return MottePasswordVerifyResult.Failure;
        }

        // A row this code did not write intact fails closed. An empty digest in particular compares equal
        // to the empty output PBKDF2 gives for a zero-length request, so every password verified against
        // such a row; a one-byte digest verified one guess in 256; and an unbounded iteration count turns
        // one sign-in into as much CPU as the row names. Only a corrupted or imported row has these shapes:
        // Hash never writes them, which is exactly why nothing else would ever notice.
        if (
            salt.Length is < MinimumSaltSize or > MaximumSaltSize
            || expected.Length is < MinimumKeySize or > MaximumKeySize
            || iterations is < MinimumIterations or > MotteIdentityOptions.MaximumPasswordIterations
        )
        {
            return MottePasswordVerifyResult.Failure;
        }

        var actual = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            expected.Length
        );
        try
        {
            var matched = CryptographicOperations.FixedTimeEquals(actual, expected);
            if (!matched)
            {
                return MottePasswordVerifyResult.Failure;
            }

            return iterations < options.Value.PasswordIterations
                ? MottePasswordVerifyResult.SuccessNeedsRehash
                : MottePasswordVerifyResult.Success;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(actual);
        }
    }
}
