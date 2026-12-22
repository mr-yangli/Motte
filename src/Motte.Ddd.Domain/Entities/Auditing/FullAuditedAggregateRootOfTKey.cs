namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key aggregate root base class with creation, modification, and soft-delete audit fields.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class FullAuditedAggregateRoot<TKey> : AuditedAggregateRoot<TKey>, Motte.Data.IFullAudited
{
    /// <summary>Creates an aggregate without assigning its key yet.</summary>
    protected FullAuditedAggregateRoot()
    {
    }

    /// <summary>Creates an aggregate with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected FullAuditedAggregateRoot(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual bool IsDeleted { get; set; }

    /// <inheritdoc />
    public virtual DateTime? DeletedAt { get; set; }
}
