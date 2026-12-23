using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>CRUD application service with separate single-item and list DTO types.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type returned for a single entity.</typeparam>
/// <typeparam name="TListDto">The DTO type returned for list items.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <typeparam name="TQueryInput">The list query input type.</typeparam>
/// <typeparam name="TCreateInput">The create input type.</typeparam>
/// <typeparam name="TUpdateInput">The update input type.</typeparam>
/// <param name="repository">Keyed repository used for persistence.</param>
/// <param name="services">Scoped service provider.</param>
public abstract class CrudAppService<
    TEntity,
    TEntityDto,
    TListDto,
    TKey,
    TQueryInput,
    TCreateInput,
    TUpdateInput>(
    IRepository<TEntity, TKey> repository,
    IServiceProvider services)
    : AbstractKeyCrudAppService<TEntity, TEntityDto, TListDto, TKey, TQueryInput, TCreateInput, TUpdateInput>(
        AsUnkeyedRepository(repository),
        services)
    where TEntity : class, IEntity<TKey>
{
    /// <summary>Gets the keyed repository used for persistence.</summary>
    protected new IRepository<TEntity, TKey> Repository => repository;

    static IRepository<TEntity> AsUnkeyedRepository(IRepository<TEntity, TKey> repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return repository as IRepository<TEntity>
            ?? new KeyedRepositoryAdapter<TEntity, TKey>(repository);
    }

    /// <inheritdoc />
    protected override ValueTask DeleteByIdAsync(TKey id) => Repository.DeleteAsync(id);

    /// <inheritdoc />
    protected override ValueTask<TEntity> GetEntityAsync(TKey id, bool tracking = true) => Repository.GetAsync(id, tracking);

    /// <inheritdoc />
    protected override void MapToEntity(TUpdateInput updateInput, TEntity entity)
    {
        if (updateInput is IEntityDto<TKey> entityDto)
        {
            entityDto.Id = entity.Id;
        }

        base.MapToEntity(updateInput, entity);
    }
}
