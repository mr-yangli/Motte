using System.ComponentModel.DataAnnotations;

namespace Motte.BlobStoring;

/// <summary>
/// One logical bucket: which provider holds it and how big its objects may get.
/// </summary>
public sealed class MotteBlobContainerOptions
{
    /// <summary>Name applications pass to <c>SaveAsync</c>. Restricted so it can be used inside a key safely.</summary>
    [Required]
    public string Name { get; set; } = string.Empty;

    /// <summary>Selects an <see cref="IMotteBlobProvider.Name"/>. Null means the root default provider.</summary>
    public string? Provider { get; set; }

    /// <summary>Per-container ceiling, when it is lower than the root <see cref="MotteBlobStoringOptions.MaxBytes"/>.</summary>
    [Range(1L, long.MaxValue)]
    public long? MaxBytes { get; set; }

    /// <summary>Upper bound on minted read-URL lifetimes for this container.</summary>
    public TimeSpan? MaxSignedUrlLifetime { get; set; }
}
