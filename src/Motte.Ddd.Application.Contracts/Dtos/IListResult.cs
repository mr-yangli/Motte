namespace Motte.Application.Dtos;

/// <summary>Standard contract for returning a list of items to clients.</summary>
/// <typeparam name="T">Type of the items.</typeparam>
public interface IListResult<T>
{
    /// <summary>Gets or sets the items.</summary>
    IReadOnlyList<T> Items { get; set; }
}
