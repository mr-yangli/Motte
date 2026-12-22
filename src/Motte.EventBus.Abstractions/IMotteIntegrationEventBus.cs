namespace Motte.EventBus;

/// <summary>Publishes integration events across the process boundary.</summary>
/// <remarks>
/// When a unit of work is active and an outbox store is registered, the event is written to the outbox in the
/// same transaction as the business change and delivered after commit. Without either, it is handed straight
/// to the transport. Delivery is at least once.
/// </remarks>
public interface IMotteIntegrationEventBus
{
    /// <summary>Publishes one integration event.</summary>
    ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
        where TEvent : IMotteIntegrationEvent;

    /// <summary>
    /// Publishes one integration event known only through the contract, typically collected by an aggregate
    /// root. The runtime type supplies the event name and payload shape.
    /// </summary>
    ValueTask PublishAsync(IMotteIntegrationEvent eventData, CancellationToken cancellationToken = default);
}
