using System.ComponentModel.DataAnnotations;

namespace Motte.Domain.Entities;

/// <summary>
/// Base class for aggregate roots with an optimistic concurrency stamp.
/// </summary>
public abstract class AggregateRoot : BasicAggregateRoot, IHasConcurrencyStamp
{
    /// <summary>Creates an aggregate root with a fresh concurrency stamp.</summary>
    protected AggregateRoot() => ConcurrencyStamp = Guid.NewGuid().ToString("N");

    /// <inheritdoc />
    [Required]
    [StringLength(ConcurrencyStampConsts.MaxLength)]
    public virtual string ConcurrencyStamp { get; set; }
}
