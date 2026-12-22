namespace Motte.Application.Dtos;

/// <summary>Marks a data transfer object representing an entity with a known key type.</summary>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
public interface IEntityDto<TKey> : IEntityDto
{
    /// <summary>Gets or sets the entity key.</summary>
    TKey Id { get; set; }
}
