namespace Motte.Application.Dtos;

/// <summary>Represents a paged result with an accompanying footer.</summary>
/// <typeparam name="TDto">Type of the data transfer objects.</typeparam>
/// <typeparam name="TFooter">Type of the footer information.</typeparam>
public interface IPagedAndFooterResult<TDto, TFooter> : IPagedResult<TDto>
{
    /// <summary>Gets the footer information of the paged result.</summary>
    TFooter Footer { get; }
}
