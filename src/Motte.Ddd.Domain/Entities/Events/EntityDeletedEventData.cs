namespace Motte.Domain.Entities.Events;

/// <summary>Event data published after an entity is deleted.</summary>
/// <typeparam name="TEntity">Type of the deleted entity.</typeparam>
/// <param name="entity">The deleted entity.</param>
[Serializable]
public class EntityDeletedEventData<TEntity>(TEntity entity) : EntityChangedEventData<TEntity>(entity);
