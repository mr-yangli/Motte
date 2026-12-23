namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key aggregate root base class that also stores the creator's display name.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class CreationAuditedAggregateRootWithUserNames<TKey>
    : CreationAuditedAggregateRoot<TKey>, Motte.Data.IHasCreatorName
{
    /// <summary>Creates an aggregate without assigning its key yet.</summary>
    protected CreationAuditedAggregateRootWithUserNames()
    {
    }

    /// <summary>Creates an aggregate with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected CreationAuditedAggregateRootWithUserNames(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual string? CreatorName { get; set; }
}
