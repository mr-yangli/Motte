using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>Read-only application service using the same DTO type for entities and list items.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type returned for entities and list items.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <typeparam name="TQueryInput">The list query input type.</typeparam>
/// <param name="repository">Keyed repository used for queries.</param>
/// <param name="services">Scoped service provider.</param>
public abstract class ReadOnlyAppService<TEntity, TEntityDto, TKey, TQueryInput>(
    IReadOnlyRepository<TEntity, TKey> repository,
    IServiceProvider services)
    : ReadOnlyAppService<TEntity, TEntityDto, TEntityDto, TKey, TQueryInput>(repository, services)
    where TEntity : class, IEntity<TKey>;
