using System.ComponentModel.DataAnnotations;

namespace Motte.Domain.Entities.Auditing;

/// <summary>Single-key entity base class that records creation time and creator.</summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class CreationAuditedEntity<TKey> : Entity<TKey>, Motte.Data.ICreationAudited
{
    /// <summary>Creates an entity without assigning its key yet.</summary>
    protected CreationAuditedEntity()
    {
    }

    /// <summary>Creates an entity with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected CreationAuditedEntity(TKey id)
        : base(id)
    {
    }

    /// <inheritdoc />
    public virtual DateTime CreationTime { get; set; }

    /// <inheritdoc />
    [StringLength(64)]
    public virtual string? CreatorId { get; set; }
}
