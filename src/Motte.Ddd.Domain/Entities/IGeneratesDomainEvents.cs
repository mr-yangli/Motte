namespace Motte.Domain.Entities;

/// <summary>
/// Implemented by entities that collect domain events while they are changed.
/// </summary>
/// <remarks>
/// Persistence adapters read the pending events after a successful save, hand them to the event bus, and
/// clear the collections so one raised event is not delivered twice.
/// </remarks>
public interface IGeneratesDomainEvents
{
    /// <summary>Gets the pending in-process domain events.</summary>
    IEnumerable<DomainEventRecord> GetLocalEvents();

    /// <summary>Gets the pending integration events meant to cross a process boundary.</summary>
    IEnumerable<DomainEventRecord> GetDistributedEvents();

    /// <summary>Clears the pending in-process domain events.</summary>
    void ClearLocalEvents();

    /// <summary>Clears the pending integration events.</summary>
    void ClearDistributedEvents();
}
