namespace Motte.Domain.Entities;

/// <summary>One event an aggregate raised, with its ordering number.</summary>
public sealed class DomainEventRecord
{
    /// <summary>Creates a record for an event raised by an aggregate.</summary>
    /// <param name="eventData">Event instance.</param>
    /// <param name="eventOrder">Monotonic order assigned by <see cref="EventOrderGenerator"/>.</param>
    public DomainEventRecord(object eventData, long eventOrder)
    {
        EventData = eventData ?? throw new ArgumentNullException(nameof(eventData));
        EventOrder = eventOrder;
    }

    /// <summary>Gets the event instance.</summary>
    public object EventData { get; }

    /// <summary>Gets the order in which the aggregate raised this event.</summary>
    public long EventOrder { get; }
}
