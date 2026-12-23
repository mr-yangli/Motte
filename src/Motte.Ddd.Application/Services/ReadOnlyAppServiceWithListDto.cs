using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>Read-only application service with separate single-item and list DTO types.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type returned for a single entity.</typeparam>
/// <typeparam name="TListDto">The DTO type returned for list items.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <typeparam name="TQueryInput">The list query input type.</typeparam>
/// <param name="repository">Keyed repository used for queries.</param>
/// <param name="services">Scoped service provider.</param>
public abstract class ReadOnlyAppService<TEntity, TEntityDto, TListDto, TKey, TQueryInput>(
    IReadOnlyRepository<TEntity, TKey> repository,
    IServiceProvider services)
    : AbstractKeyReadOnlyAppService<TEntity, TEntityDto, TListDto, TKey, TQueryInput>(
        AsUnkeyedRepository(repository),
        services)
    where TEntity : class, IEntity<TKey>
{
    /// <summary>Gets the keyed repository used for queries.</summary>
    protected IReadOnlyRepository<TEntity, TKey> Repository => repository;

    static IReadOnlyRepository<TEntity> AsUnkeyedRepository(IReadOnlyRepository<TEntity, TKey> repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return repository as IReadOnlyRepository<TEntity>
            ?? new KeyedReadOnlyRepositoryAdapter<TEntity, TKey>(repository);
    }

    /// <inheritdoc />
    protected override ValueTask<TEntity> GetEntityAsync(TKey id, bool tracking = true) => Repository.GetAsync(id, tracking);
}
