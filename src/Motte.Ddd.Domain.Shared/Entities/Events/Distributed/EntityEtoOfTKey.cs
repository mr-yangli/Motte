namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Base type for an entity ETO that exposes the entity key.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
[Serializable]
public abstract class EntityEto<TKey> : IEntityEto<TKey>
{
    /// <summary>Gets or sets the unique identifier of the entity.</summary>
    public TKey Id { get; set; } = default!;
}
