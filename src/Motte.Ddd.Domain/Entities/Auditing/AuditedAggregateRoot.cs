using System.ComponentModel.DataAnnotations;

namespace Motte.Domain.Entities.Auditing;

/// <summary>Aggregate root base class that records creation and last-modification audit fields.</summary>
public abstract class AuditedAggregateRoot : CreationAuditedAggregateRoot, Motte.Data.IModificationAudited
{
    /// <inheritdoc />
    public virtual DateTime? ModificationTime { get; set; }

    /// <inheritdoc />
    [StringLength(64)]
    public virtual string? ModifierId { get; set; }
}
