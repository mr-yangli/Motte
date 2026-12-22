namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Fallback entity ETO used when an entity type has no dedicated ETO mapping.</summary>
[Serializable]
public class EntityEto : EtoBase
{
    /// <summary>Creates an empty entity ETO for deserialization.</summary>
    public EntityEto()
    {
    }

    /// <summary>Creates an entity ETO from the entity type name and keys.</summary>
    /// <param name="entityType">Full name of the entity type.</param>
    /// <param name="keysAsString">Comma-separated entity key values.</param>
    public EntityEto(string entityType, string keysAsString)
    {
        EntityType = entityType;
        KeysAsString = keysAsString;
    }

    /// <summary>Gets or sets the full name of the entity type.</summary>
    public string EntityType { get; set; } = default!;

    /// <summary>Gets or sets the comma-separated entity key values.</summary>
    public string KeysAsString { get; set; } = default!;
}
