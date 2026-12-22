using Motte.EventBus;

namespace Motte.Domain.Entities;

/// <summary>
/// Base class for aggregate roots that collect local and distributed events.
/// </summary>
public abstract class BasicAggregateRoot : Entity, IAggregateRoot, IGeneratesDomainEvents
{
    readonly List<DomainEventRecord> _localEvents = [];
    readonly List<DomainEventRecord> _distributedEvents = [];

    /// <inheritdoc />
    public virtual IEnumerable<DomainEventRecord> GetLocalEvents() => _localEvents;

    /// <inheritdoc />
    public virtual IEnumerable<DomainEventRecord> GetDistributedEvents() => _distributedEvents;

    /// <inheritdoc />
    public virtual void ClearLocalEvents() => _localEvents.Clear();

    /// <inheritdoc />
    public virtual void ClearDistributedEvents() => _distributedEvents.Clear();

    /// <summary>Registers a same-process domain event to be published with this aggregate's save.</summary>
    /// <param name="eventData">Event to publish.</param>
    protected virtual void AddLocalEvent(IMotteDomainEvent eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        _localEvents.Add(new DomainEventRecord(eventData, EventOrderGenerator.GetNext()));
    }

    /// <summary>Registers an integration event to be published with this aggregate's save.</summary>
    /// <param name="eventData">Event to publish.</param>
    protected virtual void AddDistributedEvent(IMotteIntegrationEvent eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        _distributedEvents.Add(new DomainEventRecord(eventData, EventOrderGenerator.GetNext()));
    }
}
