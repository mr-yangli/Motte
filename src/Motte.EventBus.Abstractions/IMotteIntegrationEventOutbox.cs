namespace Motte.EventBus;

/// <summary>Persists an integration event in the same transaction as the business change that raised it.</summary>
public interface IMotteIntegrationEventOutbox
{
    /// <summary>Adds one envelope to the outbox, joining the ambient transaction when one is active.</summary>
    ValueTask EnqueueAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default);
}
