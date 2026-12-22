namespace Motte.Application.Dtos;

/// <summary>Standard contract for requesting a paged result filtered by a keyword.</summary>
public interface IPagedAndKeywordRequestInput : IPagedAndSortedRequestInput
{
    /// <summary>Gets or sets the search keyword.</summary>
    string? Keyword { get; set; }
}
