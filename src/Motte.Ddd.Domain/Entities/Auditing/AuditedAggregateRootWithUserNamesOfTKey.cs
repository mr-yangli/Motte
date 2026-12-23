namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key aggregate root base class that stores creator and last-modifier display names.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class AuditedAggregateRootWithUserNames<TKey>
    : AuditedAggregateRoot<TKey>, Motte.Data.IHasCreatorName, Motte.Data.IHasModifierName
{
    /// <summary>Creates an aggregate without assigning its key yet.</summary>
    protected AuditedAggregateRootWithUserNames()
    {
    }

    /// <summary>Creates an aggregate with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected AuditedAggregateRootWithUserNames(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }

    /// <inheritdoc />
    public virtual string? ModifierName { get; set; }
}
