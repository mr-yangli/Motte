namespace Motte.Application.Dtos;

/// <summary>DTO carrying creation audit information and a creator-name snapshot.</summary>
[Serializable]
public abstract class CreationAuditedEntityWithUserNamesDto : CreationAuditedEntityDto
{
    /// <summary>Gets or sets the creator's display name captured at creation time.</summary>
    public string? CreatorName { get; set; }
}
