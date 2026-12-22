namespace Motte.Application.Dtos;

/// <summary>Default paged, sorted, and keyword-filtered input.</summary>
[Serializable]
public class PagedAndKeywordRequestInput : PagedAndSortedRequestInput, IPagedAndKeywordRequestInput
{
    /// <summary>Gets or sets the search keyword.</summary>
    public string? Keyword { get; set; }
}
