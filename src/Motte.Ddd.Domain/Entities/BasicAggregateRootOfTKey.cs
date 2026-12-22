using Motte.EventBus;

namespace Motte.Domain.Entities;

/// <summary>
/// Base class for aggregate roots with a single key that collect local and distributed events.
/// </summary>
/// <typeparam name="TKey">Type of the primary key.</typeparam>
public abstract class BasicAggregateRoot<TKey> : Entity<TKey>, IAggregateRoot<TKey>, IGeneratesDomainEvents
{
    readonly List<DomainEventRecord> _localEvents = [];
    readonly List<DomainEventRecord> _distributedEvents = [];

    /// <summary>Creates an aggregate without assigning its key yet.</summary>
    protected BasicAggregateRoot()
    {
    }

    /// <summary>Creates an aggregate with its key already assigned.</summary>
    /// <param name="id">Primary key.</param>
    protected BasicAggregateRoot(TKey id)
        : base(id)
    {
    }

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
