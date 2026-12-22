namespace Motte.Application.Dtos;

/// <summary>Standard contract for requesting a limited number of items.</summary>
public interface IPagedSizeRequestInput
{
    /// <summary>Gets or sets the maximum number of items to return.</summary>
    int PageSize { get; set; }
}
