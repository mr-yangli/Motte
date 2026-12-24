using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>CRUD application service using the DTO type for both single-item and list results.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type returned for entities.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <typeparam name="TQueryInput">The list query input type.</typeparam>
/// <typeparam name="TCreateInput">The create input type.</typeparam>
/// <typeparam name="TUpdateInput">The update input type.</typeparam>
/// <param name="repository">Keyed repository used for persistence.</param>
public abstract class CrudAppService<TEntity, TEntityDto, TKey, TQueryInput, TCreateInput, TUpdateInput>(
    IRepository<TEntity, TKey> repository)
    : CrudAppService<TEntity, TEntityDto, TEntityDto, TKey, TQueryInput, TCreateInput, TUpdateInput>(
        repository)
    where TEntity : class, IEntity<TKey>
{
    /// <inheritdoc />
    protected override Task<TEntityDto> MapToGetListOutputDtoAsync(TEntity entity)
        => MapToGetOutputDtoAsync(entity);

    /// <inheritdoc />
    protected override TEntityDto MapToGetListOutputDto(TEntity entity)
        => MapToGetOutputDto(entity);
}
