using System.ComponentModel.DataAnnotations;
using QuickSql.Metadata;

namespace Motte.Domain.Entities;

/// <summary>
/// Base class for entities with a single primary key.
/// </summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class Entity<TKey> : Entity, Motte.Data.IEntity<TKey>
{
    /// <summary>Gets or sets the primary key.</summary>
    [Key]
    [QuickColumn(IsIdentity = TriState.No)]
    public virtual TKey Id { get; set; } = default!;

    /// <summary>Creates an entity without assigning its key yet.</summary>
    protected Entity()
    {
    }

    /// <summary>Creates an entity with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected Entity(TKey id) => Id = id;

    /// <inheritdoc />
    public override object?[] GetKeys() => [Id];

    /// <inheritdoc />
    public override string ToString() => $"[ENTITY: {GetType().Name}] Id = {Id}";
}
