using Motte.Application.Dtos;

namespace Motte.Application.Services;

/// <summary>Reads one entity and a paged list of entities.</summary>
/// <typeparam name="TEntityDto">Type returned for a single entity.</typeparam>
/// <typeparam name="TListDto">Type returned for list items.</typeparam>
/// <typeparam name="TKey">Type of the entity key.</typeparam>
/// <typeparam name="TQueryInput">Type of the list query input.</typeparam>
public interface IReadOnlyAppService<TEntityDto, TListDto, TKey, in TQueryInput> : IApplicationService
{
    /// <summary>Gets one entity by key.</summary>
    /// <param name="id">The entity key.</param>
    Task<TEntityDto> GetAsync(TKey id);

    /// <summary>Gets a page of entities matching the query input.</summary>
    /// <param name="input">The list query input.</param>
    Task<PagedResultDto<TListDto>> GetAsync(TQueryInput input);
}
