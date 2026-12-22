namespace Motte.Application.Dtos;

/// <summary>DTO exposing related creator, modifier, and deleter user DTOs.</summary>
/// <typeparam name="TUserDto">Type of the user DTO.</typeparam>
[Serializable]
public abstract class FullAuditedEntityWithUserDto<TUserDto> : FullAuditedEntityDto
{
    /// <summary>Gets or sets the creating user.</summary>
    public TUserDto? Creator { get; set; }

    /// <summary>Gets or sets the last modifying user.</summary>
    public TUserDto? Modifier { get; set; }

    /// <summary>Gets or sets the user that deleted the entity.</summary>
    public TUserDto? Deleter { get; set; }
}
