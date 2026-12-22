namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Maps entity types to the transfer object types sent for them.</summary>
public sealed class EtoMappingDictionary : Dictionary<Type, EtoMappingDictionaryItem>
{
    /// <summary>Registers a transfer object type for an entity type.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TEntityEto">The event transfer object type.</typeparam>
    /// <param name="objectMappingContextType">Optional object mapping context type.</param>
    public void Add<TEntity, TEntityEto>(Type? objectMappingContextType = null)
    {
        this[typeof(TEntity)] = new EtoMappingDictionaryItem(typeof(TEntityEto), objectMappingContextType);
    }
}
