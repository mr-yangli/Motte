namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>One configured entity-to-ETO mapping.</summary>
public sealed class EtoMappingDictionaryItem
{
    /// <summary>Creates a mapping item.</summary>
    /// <param name="etoType">The event transfer object type.</param>
    /// <param name="objectMappingContextType">Optional object mapping context type used to resolve the mapper.</param>
    public EtoMappingDictionaryItem(Type etoType, Type? objectMappingContextType = null)
    {
        ArgumentNullException.ThrowIfNull(etoType);

        EtoType = etoType;
        ObjectMappingContextType = objectMappingContextType;
    }

    /// <summary>Gets the event transfer object type.</summary>
    public Type EtoType { get; }

    /// <summary>Gets the optional object mapping context type.</summary>
    public Type? ObjectMappingContextType { get; }
}
