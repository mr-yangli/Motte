namespace Motte.Application.Dtos;

/// <summary>Standard contract for returning a page of items and the total count.</summary>
/// <typeparam name="T">Type of the items.</typeparam>
public interface IPagedResult<T> : IListResult<T>, IHasTotal;
