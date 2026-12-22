namespace Motte.Application.Dtos;

/// <summary>Base DTO for an entity with a key.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
[Serializable]
public abstract class EntityDto<TKey> : EntityDto, IEntityDto<TKey>
{
    /// <summary>Gets or sets the entity key.</summary>
    public TKey Id { get; set; } = default!;

    /// <inheritdoc />
    public override string ToString() => $"[DTO: {GetType().Name}] Id = {Id}";
}
