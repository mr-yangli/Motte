namespace Motte.Domain.Entities.Auditing;

/// <summary>Entity base class that also stores the creator's display name.</summary>
public abstract class CreationAuditedEntityWithUserNames : CreationAuditedEntity, Motte.Data.IHasCreatorName
{
    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }
}
