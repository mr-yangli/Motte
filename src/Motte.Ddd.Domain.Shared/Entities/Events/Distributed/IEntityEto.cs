namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Identifies an event transfer object that carries an entity key.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
public interface IEntityEto<TKey>
{
    /// <summary>Gets or sets the unique identifier of the entity.</summary>
    TKey Id { get; set; }
}
