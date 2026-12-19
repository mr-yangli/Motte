namespace Motte.EventBus;

/// <summary>Persists a received integration event before its handlers run, de-duplicated by message id.</summary>
public interface IMotteIntegrationEventInbox
{
    /// <summary>Stores one envelope unless its message id is already present.</summary>
    /// <returns><see langword="true"/> when the event was newly stored; <see langword="false"/> for a duplicate.</returns>
    ValueTask<bool> EnqueueAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default);
}
