using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>Base read-only application service over an entity using the default paged query input.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type returned for entities.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <param name="repository">Key-free repository used for queries.</param>
public abstract class AbstractKeyReadOnlyAppService<TEntity, TEntityDto, TKey>(
    IReadOnlyRepository<TEntity> repository)
    : AbstractKeyReadOnlyAppService<TEntity, TEntityDto, TEntityDto, TKey, PagedAndSortedRequestInput>(
        repository)
    where TEntity : class, IEntity;
