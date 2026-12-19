namespace Motte.EventBus;

/// <summary>Invokes the registered handlers of one integration event in the current scope.</summary>
public interface IMotteIntegrationEventDispatcher
{
    /// <summary>Deserializes the envelope and runs every matching handler in registration order.</summary>
    ValueTask DispatchAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default);
}
