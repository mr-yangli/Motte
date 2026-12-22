namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key entity base class with creation, modification, and soft-delete audit fields.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class FullAuditedEntity<TKey> : AuditedEntity<TKey>, Motte.Data.IFullAudited
{
    /// <summary>Creates an entity without assigning its key yet.</summary>
    protected FullAuditedEntity()
    {
    }

    /// <summary>Creates an entity with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected FullAuditedEntity(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual bool IsDeleted { get; set; }

    /// <inheritdoc />
    public virtual DateTime? DeletedAt { get; set; }
}
