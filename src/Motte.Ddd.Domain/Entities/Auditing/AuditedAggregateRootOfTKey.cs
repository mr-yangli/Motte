using System.ComponentModel.DataAnnotations;

namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key aggregate root base class that records creation and last-modification audit fields.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class AuditedAggregateRoot<TKey> : CreationAuditedAggregateRoot<TKey>, Motte.Data.IModificationAudited
{
    /// <summary>Creates an aggregate without assigning its key yet.</summary>
    protected AuditedAggregateRoot()
    {
    }

    /// <summary>Creates an aggregate with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected AuditedAggregateRoot(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual DateTime? ModificationTime { get; set; }

    /// <inheritdoc />
    [StringLength(64)]
    public virtual string? ModifierId { get; set; }
}
