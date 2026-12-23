namespace Motte.Domain.Entities.Events;

/// <summary>Event data published after an entity is updated.</summary>
/// <typeparam name="TEntity">Type of the updated entity.</typeparam>
/// <param name="entity">The updated entity.</param>
[Serializable]
public class EntityUpdatedEventData<TEntity>(TEntity entity) : EntityChangedEventData<TEntity>(entity);
