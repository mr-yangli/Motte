using Motte.Data;

namespace Motte.Application.Dtos;

/// <summary>DTO carrying creation audit information.</summary>
[Serializable]
public abstract class CreationAuditedEntityDto : EntityDto, ICreationAudited
{
    /// <inheritdoc />
    public DateTime CreationTime { get; set; }

    /// <inheritdoc />
    public string? CreatorId { get; set; }
}
