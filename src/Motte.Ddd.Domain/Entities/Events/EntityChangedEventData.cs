namespace Motte.Domain.Entities.Events;

/// <summary>Base event data for any creation, update, or deletion of an entity.</summary>
/// <typeparam name="TEntity">Type of the entity that changed.</typeparam>
/// <param name="entity">The entity that changed.</param>
[Serializable]
public class EntityChangedEventData<TEntity>(TEntity entity) : EntityEventData<TEntity>(entity);
