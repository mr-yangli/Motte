namespace Motte.Application.Dtos;

/// <summary>Standard contract for requesting a sorted result.</summary>
public interface ISortedRequestInput
{
    /// <summary>
    /// Gets or sets the sorting text: a field with optional direction, or several comma-separated fields.
    /// </summary>
    string? Sorting { get; set; }
}
