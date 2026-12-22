using System.ComponentModel.DataAnnotations;

namespace Motte.Domain.Entities.Auditing;

/// <summary>Aggregate root base class that records creation time and creator.</summary>
public abstract class CreationAuditedAggregateRoot : AggregateRoot, Motte.Data.ICreationAudited
{
    /// <inheritdoc />
    public virtual DateTime CreationTime { get; set; }

    /// <inheritdoc />
    [StringLength(64)]
    public virtual string? CreatorId { get; set; }
}
