namespace Motte.Domain.Entities.Events;

/// <summary>Publishes local and distributed events for entity changes.</summary>
public interface IEntityChangeEventHelper
{
    /// <summary>Publishes the events for a newly created entity.</summary>
    /// <param name="entity">The created entity.</param>
    /// <param name="cancellationToken">Cancels publishing.</param>
    ValueTask PublishEntityCreatedEventAsync(object entity, CancellationToken cancellationToken = default);

    /// <summary>Publishes the events for an updated entity.</summary>
    /// <param name="entity">The updated entity.</param>
    /// <param name="cancellationToken">Cancels publishing.</param>
    ValueTask PublishEntityUpdatedEventAsync(object entity, CancellationToken cancellationToken = default);

    /// <summary>Publishes the events for a deleted entity.</summary>
    /// <param name="entity">The deleted entity.</param>
    /// <param name="cancellationToken">Cancels publishing.</param>
    ValueTask PublishEntityDeletedEventAsync(object entity, CancellationToken cancellationToken = default);
}
