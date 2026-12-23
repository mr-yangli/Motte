namespace Motte.Data;

/// <summary>Captures the creating subject's display name as a snapshot.</summary>
public interface IHasCreatorName
{
    /// <summary>Gets or sets the creator name filled on insert.</summary>
    string? CreatorName { get; set; }
}
