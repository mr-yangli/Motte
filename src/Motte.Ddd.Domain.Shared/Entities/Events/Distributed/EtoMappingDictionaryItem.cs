namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>One configured entity-to-ETO mapping.</summary>
public sealed class EtoMappingDictionaryItem
{
    /// <summary>Creates a mapping item.</summary>
    /// <param name="etoType">The event transfer object type.</param>
    public EtoMappingDictionaryItem(Type etoType)
    {
        ArgumentNullException.ThrowIfNull(etoType);

        EtoType = etoType;
    }

    /// <summary>Gets the event transfer object type.</summary>
    public Type EtoType { get; }
}
