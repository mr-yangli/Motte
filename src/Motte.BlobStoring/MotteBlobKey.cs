using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Motte.BlobStoring;

/// <summary>
/// Turns a caller's container and display name into a key the provider can be handed without further thought.
/// </summary>
/// <remarks>
/// <para>
/// The caller never supplies a key. That is the whole point: a key derived from user text is a path the user
/// wrote, and every provider in this family has had a traversal story. What the caller supplies is a name to
/// display later, which survives here only as safe fragments plus a GUID segment so two uploads never collide.
/// </para>
/// <para>
/// Input that cannot be made safe is refused rather than mangled: a display name arriving as
/// <c>../../etc/passwd</c> is not renamed, it is rejected with the same code the storage layer reports.
/// </para>
/// </remarks>
public static class MotteBlobKey
{
    /// <summary>Container names the framework accepts: short enough to survive every provider's bucket rules.</summary>
    public const int MaxContainerLength = 32;

    /// <summary>Builds the stored key, or reports which rule the input broke.</summary>
    public static (string? Key, string? ErrorCode) Build(string container, string displayName, DateTimeOffset now)
    {
        if (!IsSafeContainer(container))
        {
            return (null, MotteBlobErrorCodes.InvalidContainer);
        }

        var leaf = SanitizeLeaf(displayName);
        if (leaf is null)
        {
            return (null, MotteBlobErrorCodes.InvalidKey);
        }

        var key = new StringBuilder(container.Length + leaf.Length + 48)
            .Append(container)
            .Append('/')
            .Append(now.Year.ToString(CultureInfo.InvariantCulture))
            .Append('/')
            .Append(now.Month.ToString("D2", CultureInfo.InvariantCulture))
            .Append('/')
            .Append(Guid.NewGuid().ToString("N"))
            .Append('/')
            .Append(leaf)
            .ToString();

        return (key, null);
    }

    /// <summary>Whether a container name is one the framework will accept.</summary>
    public static bool IsSafeContainer(string? container)
    {
        if (string.IsNullOrEmpty(container) || container.Length > MaxContainerLength)
        {
            return false;
        }

        foreach (var character in container)
        {
            if (character is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '.'))
            {
                return false;
            }
        }

        return container[0] is (>= 'a' and <= 'z') or (>= '0' and <= '9');
    }

    /// <summary>Whether a produced key stays inside its container: no traversal, no absolute path, no control bytes.</summary>
    public static bool IsSafeKey(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 1024 || key.Contains('\\', StringComparison.Ordinal) || Path.IsPathRooted(key))
        {
            return false;
        }

        foreach (var character in key)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return key.Split('/', StringSplitOptions.RemoveEmptyEntries).All(segment => segment != "..");
    }

    static string? SanitizeLeaf(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 240)
        {
            return null;
        }

        var builder = new StringBuilder(displayName.Length);
        foreach (var character in displayName)
        {
            if (char.IsLetterOrDigit(character) || character is '.' or '-' or '_')
            {
                builder.Append(character);
            }
            else if (builder.Length > 0 && builder[^1] != '_')
            {
                builder.Append('_');
            }
        }

        var leaf = builder.ToString().Trim('.', '_');
        if (leaf.Length == 0 || leaf.Contains("..", StringComparison.Ordinal) || IsReservedLeaf(leaf))
        {
            return null;
        }

        return leaf;
    }

    /// <summary>
    /// Names a Windows host treats as a device rather than a file. Modern Windows has relaxed this, so the rule
    /// is kept for the deployments that have not, where the failure would otherwise surface as an I/O error with
    /// a misleading code.
    /// </summary>
    static bool IsReservedLeaf(string leaf)
    {
        var stem = leaf.Split('.', 2)[0];
        if (stem.Length is not (3 or 4) || stem[0] is not ('C' or 'L' or 'A' or 'N' or 'P' or 'c' or 'l' or 'a' or 'n' or 'p'))
        {
            return false;
        }

        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || IsNumberedDevice(stem, "COM")
            || IsNumberedDevice(stem, "LPT");
    }

    static bool IsNumberedDevice(string stem, string prefix)
        => stem.Length == prefix.Length + 1
            && stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && stem[^1] is >= '0' and <= '9';

    /// <summary>Hex SHA-256 over a stream, computed while the caller streams it.</summary>
    public static async Task<string> Sha256HexAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            hasher.AppendData(buffer, 0, read);
        }

        return Convert.ToHexString(hasher.GetHashAndReset());
    }
}
