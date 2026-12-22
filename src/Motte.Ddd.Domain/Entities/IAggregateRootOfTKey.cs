namespace Motte.Domain.Entities;

/// <summary>
/// Marks an aggregate root identified by a single <see cref="Motte.Data.IEntity{TKey}.Id"/> key.
/// </summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public interface IAggregateRoot<TKey> : Motte.Data.IEntity<TKey>, IAggregateRoot
{
}
