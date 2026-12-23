namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key entity base class that also stores the creator's display name.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class CreationAuditedEntityWithUserNames<TKey> : CreationAuditedEntity<TKey>, Motte.Data.IHasCreatorName
{
    /// <summary>Creates an entity without assigning its key yet.</summary>
    protected CreationAuditedEntityWithUserNames()
    {
    }

    /// <summary>Creates an entity with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected CreationAuditedEntityWithUserNames(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }
}
