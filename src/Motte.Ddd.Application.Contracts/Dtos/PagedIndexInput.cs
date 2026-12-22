using System.ComponentModel.DataAnnotations;

namespace Motte.Application.Dtos;

/// <summary>Default one-based paging input.</summary>
[Serializable]
public class PagedIndexInput : PagedSizeRequestInput, IPagedRequestInput
{
    /// <summary>Gets or sets the one-based page number. Defaults to 1.</summary>
    [Range(1, int.MaxValue)]
    public virtual int PageIndex { get; set; } = 1;
}
