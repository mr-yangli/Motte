using Microsoft.Extensions.DependencyInjection;
using Motte.Conventions;

namespace Motte.EventBus;

/// <summary>Handles one integration event type and the types that derive from it.</summary>
/// <typeparam name="TEvent">Event handled, including every type that derives from it.</typeparam>
/// <remarks>
/// Handlers are discovered by the convention scan and run in registration order. A failure propagates to the
/// transport, which redelivers or dead-letters the message; handlers must therefore be idempotent.
/// </remarks>
[MotteCollectionContract(ServiceLifetime.Scoped)]
public interface IMotteIntegrationEventHandler<in TEvent> : IMotteIntegrationEventHandler
    where TEvent : IMotteIntegrationEvent
{
    /// <summary>Handles one event.</summary>
    ValueTask HandleAsync(TEvent eventData, CancellationToken cancellationToken);

    /// <inheritdoc />
    Type IMotteIntegrationEventHandler.EventType => typeof(TEvent);

    /// <inheritdoc />
    ValueTask IMotteIntegrationEventHandler.HandleAsync(object eventData, CancellationToken cancellationToken)
        => HandleAsync((TEvent)eventData, cancellationToken);
}
