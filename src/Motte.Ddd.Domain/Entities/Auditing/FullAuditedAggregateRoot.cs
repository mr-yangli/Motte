namespace Motte.Domain.Entities.Auditing;

/// <summary>Aggregate root base class with creation, modification, and soft-delete audit fields.</summary>
public abstract class FullAuditedAggregateRoot : AuditedAggregateRoot, Motte.Data.IFullAudited
{
    /// <inheritdoc />
    public virtual bool IsDeleted { get; set; }

    /// <inheritdoc />
    public virtual DateTime? DeletedAt { get; set; }
}
