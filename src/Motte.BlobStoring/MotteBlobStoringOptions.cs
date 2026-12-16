using System.ComponentModel.DataAnnotations;

namespace Motte.BlobStoring;

/// <summary>
/// Object-storage settings, read from <c>Motte:BlobStoring</c>.
/// </summary>
/// <remarks>
/// The bounds are enforced by <see cref="MotteBlobStoringModule"/> rather than by data-annotation attributes:
/// the framework's option binding does not run <c>ValidateDataAnnotations</c>, and an attribute that nothing
/// reads is a second, decorative copy of a rule that already exists in code.
/// </remarks>
public sealed class MotteBlobStoringOptions
{
    /// <summary>Configuration section this type is bound to when the host binds it explicitly.</summary>
    public const string SectionName = "Motte:BlobStoring";

    /// <summary>Provider name used by containers that do not select one.</summary>
    public string DefaultProvider { get; set; } = LocalProviderName;

    /// <summary>Name of the built-in filesystem provider, which is the only provider that needs no server.</summary>
    public const string LocalProviderName = "local";

    /// <summary>Root directory for the local provider. Required when that provider is in use.</summary>
    public string? LocalRoot { get; set; }

    /// <summary>Ceiling for one object, before any per-container tightening.</summary>
    public long MaxBytes { get; set; } = 64L * 1024 * 1024;

    /// <summary>Copy buffer between stream and provider. The write path never holds more than this plus the provider's own buffer.</summary>
    public int BufferSize { get; set; } = 81920;

    /// <summary>Longest read URL the framework will mint. Anything above 7 days belongs in an application rule, not a query string.</summary>
    public long MaxSignedUrlLifetimeTicks { get; set; } = TimeSpan.FromHours(1).Ticks;

    /// <summary>Containers the application may name. An unlisted container is refused rather than created on demand.</summary>
    public List<MotteBlobContainerOptions> Containers { get; } = [];

    /// <summary>Smallest copy buffer worth configuring, below which a large upload is pure syscall overhead.</summary>
    public const int MinBufferSize = 1024;

    /// <summary>Largest copy buffer worth configuring, which is also the most the write path holds per stream.</summary>
    public const int MaxBufferSize = 16 * 1024 * 1024;

    /// <summary>Longest read-URL lifetime the framework will accept, whatever a host configures.</summary>
    public static readonly TimeSpan SignedUrlLifetimeCeiling = TimeSpan.FromDays(7);

    /// <summary>Resolves a container by name, or <see langword="null"/> when it was never declared.</summary>
    public MotteBlobContainerOptions? FindContainer(string container)
        => Containers.Find(candidate => string.Equals(candidate.Name, container, StringComparison.Ordinal));

    /// <summary>Upper bound applied to one container's objects.</summary>
    public long ResolveMaxBytes(MotteBlobContainerOptions container)
        => Math.Min(MaxBytes, container.MaxBytes ?? MaxBytes);

    /// <summary>Upper bound on a read URL's lifetime for one container.</summary>
    public TimeSpan ResolveMaxSignedUrlLifetime(MotteBlobContainerOptions container)
    {
        var ceiling = TimeSpan.FromTicks(MaxSignedUrlLifetimeTicks);
        var narrowed = container.MaxSignedUrlLifetime is { } limit && limit < ceiling ? limit : ceiling;
        return narrowed > TimeSpan.Zero ? narrowed : TimeSpan.Zero;
    }
}
