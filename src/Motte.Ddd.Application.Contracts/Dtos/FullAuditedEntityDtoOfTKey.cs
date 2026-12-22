using Motte.Data;

namespace Motte.Application.Dtos;

/// <summary>Keyed DTO carrying creation, modification, and soft-delete audit information.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
[Serializable]
public abstract class FullAuditedEntityDto<TKey> : AuditedEntityDto<TKey>, IFullAudited
{
    /// <inheritdoc />
    public bool IsDeleted { get; set; }

    /// <inheritdoc />
    public DateTime? DeletedAt { get; set; }
}
