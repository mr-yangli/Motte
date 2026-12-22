using Motte.Data;

namespace Motte.Application.Dtos;

/// <summary>DTO carrying creation, modification, and soft-delete audit information.</summary>
[Serializable]
public abstract class FullAuditedEntityDto : AuditedEntityDto, IFullAudited
{
    /// <inheritdoc />
    public bool IsDeleted { get; set; }

    /// <inheritdoc />
    public DateTime? DeletedAt { get; set; }
}
