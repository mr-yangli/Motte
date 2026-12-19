namespace Motte.EventBus;

/// <summary>Non-generic view of an integration event handler, used by a dispatcher that knows the runtime type.</summary>
public interface IMotteIntegrationEventHandler
{
    /// <summary>Event type this handler accepts.</summary>
    Type EventType { get; }

    /// <summary>Handles one event instance.</summary>
    ValueTask HandleAsync(object eventData, CancellationToken cancellationToken);
}
