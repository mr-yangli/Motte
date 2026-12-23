using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>Base read-only application service over an entity with a custom query input.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type returned for entities and list items.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <typeparam name="TQueryInput">The list query input type.</typeparam>
/// <param name="repository">Key-free repository used for queries.</param>
/// <param name="services">Scoped service provider.</param>
public abstract class AbstractKeyReadOnlyAppService<TEntity, TEntityDto, TKey, TQueryInput>(
    IReadOnlyRepository<TEntity> repository,
    IServiceProvider services)
    : AbstractKeyReadOnlyAppService<TEntity, TEntityDto, TEntityDto, TKey, TQueryInput>(repository, services)
    where TEntity : class, IEntity;
