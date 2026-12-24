using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>CRUD application service with a custom list query input and DTO create/update inputs.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <typeparam name="TGetListInput">The list query input type.</typeparam>
/// <param name="repository">Keyed repository used for persistence.</param>
public abstract class CrudAppService<TEntity, TEntityDto, TKey, TGetListInput>(
    IRepository<TEntity, TKey> repository)
    : CrudAppService<TEntity, TEntityDto, TKey, TGetListInput, TEntityDto>(repository)
    where TEntity : class, IEntity<TKey>;
