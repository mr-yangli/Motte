namespace Motte.Application.Dtos;

/// <summary>Default paged result with accompanying footer information.</summary>
/// <typeparam name="TDto">Type of the data transfer objects.</typeparam>
/// <typeparam name="TFooter">Type of the footer information.</typeparam>
public class PagedAndFooterResultDto<TDto, TFooter> : PagedResultDto<TDto>, IPagedAndFooterResult<TDto, TFooter>
{
    /// <summary>Creates a paged result with a footer.</summary>
    /// <param name="total">Total count of items matching the query.</param>
    /// <param name="items">Items in the current page.</param>
    /// <param name="footer">Footer information.</param>
    public PagedAndFooterResultDto(long total, IReadOnlyList<TDto> items, TFooter footer)
        : base(total, items)
    {
        Footer = footer;
    }

    /// <inheritdoc />
    public TFooter Footer { get; }

    /// <summary>Creates a paged result with a footer.</summary>
    /// <param name="total">Total count of items matching the query.</param>
    /// <param name="items">Items in the current page.</param>
    /// <param name="footer">Footer information.</param>
    /// <returns>The created paged result.</returns>
    public static PagedAndFooterResultDto<TDto, TFooter> Create(
        long total,
        IReadOnlyList<TDto> items,
        TFooter footer)
        => new(total, items, footer);
}
