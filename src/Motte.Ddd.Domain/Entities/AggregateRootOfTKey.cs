using System.ComponentModel.DataAnnotations;

namespace Motte.Domain.Entities;

/// <summary>
/// Base class for aggregate roots with a single key and an optimistic concurrency stamp.
/// </summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class AggregateRoot<TKey> : BasicAggregateRoot<TKey>, IHasConcurrencyStamp
{
    /// <summary>Creates an aggregate root with a fresh concurrency stamp.</summary>
    protected AggregateRoot() => ConcurrencyStamp = Guid.NewGuid().ToString("N");

    /// <summary>Creates an aggregate root with its key already assigned and a fresh concurrency stamp.</summary>
    /// <param name="id">Primary key.</param>
    protected AggregateRoot(TKey id)
        : base(id)
        => ConcurrencyStamp = Guid.NewGuid().ToString("N");

    /// <inheritdoc />
    [Required]
    [StringLength(ConcurrencyStampConsts.MaxLength)]
    public virtual string ConcurrencyStamp { get; set; }
}
