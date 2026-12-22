namespace Motte.Application.Dtos;

/// <summary>Keyed DTO carrying creation audit information and a creator-name snapshot.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
[Serializable]
public abstract class CreationAuditedEntityWithUserNamesDto<TKey> : CreationAuditedEntityDto<TKey>
{
    /// <summary>Gets or sets the creator's display name captured at creation time.</summary>
    public string? CreatorName { get; set; }
}
