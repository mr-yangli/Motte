namespace Motte.Application.Dtos;

/// <summary>Standard contract for requesting a paged and sorted result.</summary>
public interface IPagedAndSortedRequestInput : IPagedRequestInput, ISortedRequestInput;
