namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Maps an entity instance to the event transfer object sent for it.</summary>
public interface IEntityToEtoMapper
{
    /// <summary>Returns the transfer object for an entity, or <see langword="null"/> when no mapping applies.</summary>
    /// <param name="entityObj">The entity instance.</param>
    object? Map(object entityObj);
}
