namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key entity base class that stores creator and last-modifier display names.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class AuditedEntityWithUserNames<TKey>
    : AuditedEntity<TKey>, Motte.Data.IHasCreatorName, Motte.Data.IHasModifierName
{
    /// <summary>Creates an entity without assigning its key yet.</summary>
    protected AuditedEntityWithUserNames()
    {
    }

    /// <summary>Creates an entity with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected AuditedEntityWithUserNames(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }

    /// <inheritdoc />
    public virtual string? ModifierName { get; set; }
}
