namespace Motte.Application.Dtos;

/// <summary>Standard contract for requesting a paged result.</summary>
public interface IPagedRequestInput : IPagedSizeRequestInput
{
    /// <summary>Gets or sets the one-based page number.</summary>
    int PageIndex { get; set; }
}
