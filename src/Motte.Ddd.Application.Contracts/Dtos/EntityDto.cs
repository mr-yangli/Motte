namespace Motte.Application.Dtos;

/// <summary>Base DTO for an entity without exposing its key type.</summary>
[Serializable]
public abstract class EntityDto : IEntityDto
{
    /// <inheritdoc />
    public override string ToString() => $"[DTO: {GetType().Name}]";
}
