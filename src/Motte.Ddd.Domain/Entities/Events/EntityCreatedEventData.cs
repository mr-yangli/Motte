namespace Motte.Domain.Entities.Events;

/// <summary>Event data published after an entity is created.</summary>
/// <typeparam name="TEntity">Type of the created entity.</typeparam>
/// <param name="entity">The created entity.</param>
[Serializable]
public class EntityCreatedEventData<TEntity>(TEntity entity) : EntityChangedEventData<TEntity>(entity);
