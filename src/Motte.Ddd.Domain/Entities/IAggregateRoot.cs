namespace Motte.Domain.Entities;

/// <summary>
/// Marks an aggregate root whose key may be composite or not named <c>Id</c>.
/// </summary>
public interface IAggregateRoot : Motte.Data.IEntity
{
}
