namespace Motte.Data;

/// <summary>Captures the subject's display name when a row is soft deleted.</summary>
public interface IHasDeleterName
{
    /// <summary>Gets or sets the deleting subject name filled on delete.</summary>
    string? DeleterName { get; set; }
}
