using Motte.Data;

namespace Motte.Application.Dtos;

/// <summary>DTO carrying creation and modification audit information.</summary>
[Serializable]
public abstract class AuditedEntityDto : CreationAuditedEntityDto, IModificationAudited
{
    /// <inheritdoc />
    public DateTime? ModificationTime { get; set; }

    /// <inheritdoc />
    public string? ModifierId { get; set; }
}
