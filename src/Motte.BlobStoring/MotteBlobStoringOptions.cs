using System.ComponentModel.DataAnnotations;

namespace Motte.BlobStoring;

/// <summary>
/// Object-storage settings, read from <c>Motte:BlobStoring</c>.
/// </summary>
/// <remarks>
/// Every bound value carries <c>ValidateOnStart</c> consequences: a size cap of zero, a negative buffer or an
/// absurd signed-URL lifetime is a deployment mistake that should stop the host, not surface as a request that
/// quietly stores nothing.
/// </remarks>
public sealed class MotteBlobStoringOptions
{
    /// <summary>Configuration section this type is bound to when the host binds it explicitly.</summary>
    public const string SectionName = "Motte:BlobStoring";

    /// <summary>Provider name used by containers that do not select one.</summary>
    [Required]
    public string DefaultProvider { get; set; } = LocalProviderName;

    /// <summary>Name of the built-in filesystem provider, which is the only provider that needs no server.</summary>
    public const string LocalProviderName = "local";

    /// <summary>Root directory for the local provider. Required when that provider is in use.</summary>
    public string? LocalRoot { get; set; }

    /// <summary>Ceiling for one object, before any per-container tightening.</summary>
    [Range(1L, long.MaxValue)]
    public long MaxBytes { get; set; } = 64L * 1024 * 1024;

    /// <summary>Copy buffer between stream and provider. The write path never holds more than this plus the provider's own buffer.</summary>
    [Range(1024, 16 * 1024 * 1024)]
    public int BufferSize { get; set; } = 81920;

    /// <summary>Longest read URL the framework will mint. Anything above 7 days belongs in an application rule, not a query string.</summary>
    [Range(typeof(long), "1", "6048000000000")]
    public long MaxSignedUrlLifetimeTicks { get; set; } = TimeSpan.FromHours(1).Ticks;

    /// <summary>Containers the application may name. An unlisted container is refused rather than created on demand.</summary>
    public List<MotteBlobContainerOptions> Containers { get; } = [];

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
