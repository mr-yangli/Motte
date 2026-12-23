using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>CRUD application service using the default paged and sorted query input.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <param name="repository">Keyed repository used for persistence.</param>
/// <param name="services">Scoped service provider.</param>
public abstract class CrudAppService<TEntity, TEntityDto, TKey>(
    IRepository<TEntity, TKey> repository,
    IServiceProvider services)
    : CrudAppService<TEntity, TEntityDto, TKey, PagedAndSortedRequestInput>(repository, services)
    where TEntity : class, IEntity<TKey>;
