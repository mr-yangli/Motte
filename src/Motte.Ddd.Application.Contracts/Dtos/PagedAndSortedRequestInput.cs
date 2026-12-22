namespace Motte.Application.Dtos;

/// <summary>Default paged and sorted input.</summary>
[Serializable]
public class PagedAndSortedRequestInput : PagedIndexInput, IPagedAndSortedRequestInput
{
    /// <summary>Gets or sets the sorting text.</summary>
    public virtual string? Sorting { get; set; }
}
