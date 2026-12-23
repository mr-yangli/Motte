namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key aggregate root base class that stores creator, modifier, and deleter display names.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class FullAuditedAggregateRootWithUserNames<TKey>
    : FullAuditedAggregateRoot<TKey>, Motte.Data.IHasCreatorName, Motte.Data.IHasModifierName, Motte.Data.IHasDeleterName
{
    /// <summary>Creates an aggregate without assigning its key yet.</summary>
    protected FullAuditedAggregateRootWithUserNames()
    {
    }

    /// <summary>Creates an aggregate with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected FullAuditedAggregateRootWithUserNames(TKey id)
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
