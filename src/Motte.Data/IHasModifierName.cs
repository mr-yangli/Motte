namespace Motte.Data;

/// <summary>Captures the last modifying subject's display name as a snapshot.</summary>
public interface IHasModifierName
{
    /// <summary>Gets or sets the last modifier name filled on update.</summary>
    string? ModifierName { get; set; }
}
