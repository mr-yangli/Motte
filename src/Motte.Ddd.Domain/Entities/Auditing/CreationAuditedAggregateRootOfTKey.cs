using System.ComponentModel.DataAnnotations;

namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key aggregate root base class that records creation time and creator.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class CreationAuditedAggregateRoot<TKey> : AggregateRoot<TKey>, Motte.Data.ICreationAudited
{
    /// <summary>Creates an aggregate without assigning its key yet.</summary>
    protected CreationAuditedAggregateRoot()
    {
    }

    /// <summary>Creates an aggregate with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected CreationAuditedAggregateRoot(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual DateTime CreationTime { get; set; }

    /// <inheritdoc />
    [StringLength(64)]
    public virtual string? CreatorId { get; set; }
}
