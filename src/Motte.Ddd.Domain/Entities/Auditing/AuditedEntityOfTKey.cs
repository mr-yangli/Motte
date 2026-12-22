using System.ComponentModel.DataAnnotations;

namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key entity base class that records creation and last-modification audit fields.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class AuditedEntity<TKey> : CreationAuditedEntity<TKey>, Motte.Data.IModificationAudited
{
    /// <summary>Creates an entity without assigning its key yet.</summary>
    protected AuditedEntity()
    {
    }

    /// <summary>Creates an entity with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected AuditedEntity(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual DateTime? ModificationTime { get; set; }

    /// <inheritdoc />
    [StringLength(64)]
    public virtual string? ModifierId { get; set; }
}
