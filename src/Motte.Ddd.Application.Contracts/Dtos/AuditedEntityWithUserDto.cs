namespace Motte.Application.Dtos;

/// <summary>DTO exposing related creator and modifier user DTOs.</summary>
/// <typeparam name="TUserDto">Type of the user DTO.</typeparam>
[Serializable]
public abstract class AuditedEntityWithUserDto<TUserDto> : AuditedEntityDto
{
    /// <summary>Gets or sets the creating user.</summary>
    public TUserDto? Creator { get; set; }

    /// <summary>Gets or sets the last modifying user.</summary>
    public TUserDto? Modifier { get; set; }
}
