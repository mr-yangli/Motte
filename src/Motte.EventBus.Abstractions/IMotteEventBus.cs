namespace Motte.EventBus;

/// <summary>Publishes domain events into the unit of work that produced them.</summary>
public interface IMotteEventBus
{
    /// <summary>
    /// Publishes an event whose handlers run before the active unit of work commits, so their writes join
    /// the same transaction. Without an active unit of work, handlers run immediately.
    /// </summary>
    ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
        where TEvent : IMotteDomainEvent;

    /// <summary>
    /// Publishes an event known only through the domain event contract, typically one collected by an
    /// aggregate root. The runtime type still selects the handlers.
    /// </summary>
    ValueTask PublishAsync(IMotteDomainEvent eventData, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes an event whose handlers run only after a successful commit, for effects that must not
    /// happen if the transaction is lost. Failures in these handlers are reported rather than turned back
    /// into a failed commit, so the work has to be idempotent or reconcilable.
    /// </summary>
    ValueTask PublishAfterCommitAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
        where TEvent : IMotteDomainEvent;

    /// <summary>
    /// Publishes an event known only through the domain event contract so its handlers run after commit.
    /// </summary>
    ValueTask PublishAfterCommitAsync(IMotteDomainEvent eventData, CancellationToken cancellationToken = default);
}
