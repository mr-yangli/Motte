using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>Base read-only application service over an entity using the default paged query input.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type returned for entities.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <param name="repository">Key-free repository used for queries.</param>
/// <param name="services">Scoped service provider.</param>
public abstract class AbstractKeyReadOnlyAppService<TEntity, TEntityDto, TKey>(
    IReadOnlyRepository<TEntity> repository,
    IServiceProvider services)
    : AbstractKeyReadOnlyAppService<TEntity, TEntityDto, TEntityDto, TKey, PagedAndSortedRequestInput>(
        repository,
        services)
    where TEntity : class, IEntity;
