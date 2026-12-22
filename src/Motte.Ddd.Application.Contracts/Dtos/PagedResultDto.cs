namespace Motte.Application.Dtos;

/// <summary>Default paged result carrying the current page items and total count.</summary>
/// <typeparam name="T">Type of the items.</typeparam>
[Serializable]
public class PagedResultDto<T> : ListResultDto<T>, IPagedResult<T>
{
    /// <summary>Creates an empty paged result.</summary>
    public PagedResultDto()
    {
    }

    /// <summary>Creates a paged result.</summary>
    /// <param name="total">Total count of items matching the query.</param>
    /// <param name="items">Items in the current page.</param>
    public PagedResultDto(long total, IReadOnlyList<T> items)
        : base(items)
    {
        Total = total;
    }

    /// <inheritdoc />
    public long Total { get; set; }

    /// <summary>Creates a paged result.</summary>
    /// <param name="total">Total count of items matching the query.</param>
    /// <param name="items">Items in the current page.</param>
    /// <returns>The created paged result.</returns>
    public static PagedResultDto<T> Create(long total, IReadOnlyList<T> items) => new(total, items);
}
