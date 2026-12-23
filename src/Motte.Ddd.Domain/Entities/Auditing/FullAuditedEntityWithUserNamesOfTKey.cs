namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key entity base class that stores creator, modifier, and deleter display names.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class FullAuditedEntityWithUserNames<TKey>
    : FullAuditedEntity<TKey>, Motte.Data.IHasCreatorName, Motte.Data.IHasModifierName, Motte.Data.IHasDeleterName
{
    /// <summary>Creates an entity without assigning its key yet.</summary>
    protected FullAuditedEntityWithUserNames()
    {
    }

    /// <summary>Creates an entity with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected FullAuditedEntityWithUserNames(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }

    /// <inheritdoc />
    public virtual string? ModifierName { get; set; }

    /// <inheritdoc />
    public virtual string? DeleterName { get; set; }
}
