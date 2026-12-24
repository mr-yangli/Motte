using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>CRUD application service using the default paged and sorted query input.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <param name="repository">Keyed repository used for persistence.</param>
public abstract class CrudAppService<TEntity, TEntityDto, TKey>(
    IRepository<TEntity, TKey> repository)
    : CrudAppService<TEntity, TEntityDto, TKey, PagedAndSortedRequestInput>(repository)
    where TEntity : class, IEntity<TKey>;
