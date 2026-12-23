namespace Motte.Domain.Entities.Auditing;

/// <summary>Aggregate root base class that also stores the creator's display name.</summary>
public abstract class CreationAuditedAggregateRootWithUserNames : CreationAuditedAggregateRoot, Motte.Data.IHasCreatorName
{
    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }
}
