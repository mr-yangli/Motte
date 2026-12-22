using Motte.Data;

namespace Motte.Application.Dtos;

/// <summary>Keyed DTO carrying creation and modification audit information.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
[Serializable]
public abstract class AuditedEntityDto<TKey> : CreationAuditedEntityDto<TKey>, IModificationAudited
{
    /// <inheritdoc />
    public DateTime? ModificationTime { get; set; }

    /// <inheritdoc />
    public string? ModifierId { get; set; }
}
