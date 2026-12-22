namespace Motte.Application.Dtos;

/// <summary>Default list result carrying the items.</summary>
/// <typeparam name="T">Type of the items.</typeparam>
[Serializable]
public class ListResultDto<T> : IListResult<T>
{
    IReadOnlyList<T>? _items;

    /// <summary>Creates an empty list result.</summary>
    public ListResultDto()
    {
    }

    /// <summary>Creates a list result containing the given items.</summary>
    /// <param name="items">The list items.</param>
    public ListResultDto(IReadOnlyList<T> items)
    {
        Items = items;
    }

    /// <inheritdoc />
    public IReadOnlyList<T> Items
    {
        get => _items ??= [];
        set => _items = value;
    }

    /// <summary>Creates a list result containing the given items.</summary>
    /// <param name="items">The list items.</param>
    /// <returns>The created list result.</returns>
    public static ListResultDto<T> Create(IReadOnlyList<T> items) => new(items);
}
