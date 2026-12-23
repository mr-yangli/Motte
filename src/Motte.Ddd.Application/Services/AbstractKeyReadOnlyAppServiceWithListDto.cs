using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Repositories;
using QuickSql.Query;

namespace Motte.Application.Services;

/// <summary>Base read-only application service with separate single-item and list DTO types.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TGetOutputDto">The DTO type returned for a single entity.</typeparam>
/// <typeparam name="TGetListOutputDto">The DTO type returned for list items.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <typeparam name="TGetListInput">The list query input type.</typeparam>
/// <param name="repository">Key-free repository used for queries.</param>
/// <param name="services">Scoped service provider.</param>
public abstract class AbstractKeyReadOnlyAppService<
    TEntity,
    TGetOutputDto,
    TGetListOutputDto,
    TKey,
    TGetListInput>(
    IReadOnlyRepository<TEntity> repository,
    IServiceProvider services)
    : ApplicationService(services),
        IReadOnlyAppService<TGetOutputDto, TGetListOutputDto, TKey, TGetListInput>
    where TEntity : class, IEntity
{
    /// <summary>Gets the repository used for queries.</summary>
    protected IReadOnlyRepository<TEntity> ReadOnlyRepository => repository;

    /// <summary>Gets or sets the permission policy for reading a single entity.</summary>
    protected virtual string? GetPolicyName { get; set; }

    /// <summary>Gets or sets the permission policy for listing entities.</summary>
    protected virtual string? GetListPolicyName { get; set; }

    /// <inheritdoc />
    public virtual async Task<TGetOutputDto> GetAsync(TKey id)
    {
        await CheckGetPolicyAsync();

        TEntity entity = await GetEntityAsync(id, tracking: false);

        return await MapToGetOutputDtoAsync(entity);
    }

    /// <inheritdoc />
    public virtual async Task<PagedResultDto<TGetListOutputDto>> GetAsync(TGetListInput input)
    {
        await CheckGetListPolicyAsync();

        IQuery<TEntity> query = await CreateFilteredQueryAsync(input);
        int totalCount = await query.CountAsync();

        var entityDtos = new List<TGetListOutputDto>();

        if (totalCount > 0)
        {
            query = ApplySorting(query, input);
            query = ApplyPaging(query, input);

            List<TEntity> entities = await query.ToListAsync();
            entityDtos = await MapToGetListOutputDtosAsync(entities);
        }

        return PagedResultDto<TGetListOutputDto>.Create(totalCount, entityDtos);
    }

    /// <summary>Gets one entity by its key.</summary>
    /// <param name="id">The entity key.</param>
    /// <param name="tracking">Whether the returned entity should remain attached to the session.</param>
    /// <returns>The entity, tracked unless the caller read it for output only.</returns>
    protected abstract ValueTask<TEntity> GetEntityAsync(TKey id, bool tracking = true);

    /// <summary>Checks the single-entity read policy.</summary>
    /// <returns>A task that completes when access is granted.</returns>
    protected virtual Task CheckGetPolicyAsync() => CheckPolicyAsync(GetPolicyName);

    /// <summary>Checks the list read policy.</summary>
    /// <returns>A task that completes when access is granted.</returns>
    protected virtual Task CheckGetListPolicyAsync() => CheckPolicyAsync(GetListPolicyName);

    /// <summary>Applies sorting to the query when the input carries sorting text.</summary>
    /// <param name="query">The query to sort.</param>
    /// <param name="input">The list query input.</param>
    /// <returns>The sorted query.</returns>
    protected virtual IQuery<TEntity> ApplySorting(IQuery<TEntity> query, TGetListInput input)
    {
        if (input is ISortedRequestInput sortInput && !string.IsNullOrWhiteSpace(sortInput.Sorting))
        {
            return query.OrderBy(sortInput.Sorting!);
        }

        return query;
    }

    /// <summary>Applies paging to the query when the input carries paging information.</summary>
    /// <param name="query">The query to page.</param>
    /// <param name="input">The list query input.</param>
    /// <returns>The paged query.</returns>
    protected virtual IQuery<TEntity> ApplyPaging(IQuery<TEntity> query, TGetListInput input)
    {
        if (input is IPagedRequestInput pagedInput)
        {
            return query.PageBy(pagedInput);
        }

        if (input is IPagedSizeRequestInput limitedInput)
        {
            return query.Take(limitedInput.PageSize);
        }

        return query;
    }

    /// <summary>Creates the filtered query for a list request.</summary>
    /// <param name="input">The list query input.</param>
    /// <returns>The filtered, unsorted, and unpaged query.</returns>
    protected virtual Task<IQuery<TEntity>> CreateFilteredQueryAsync(TGetListInput input)
        => Task.FromResult(ReadOnlyRepository.Query());

    /// <summary>Maps an entity to the single-item DTO asynchronously.</summary>
    /// <param name="entity">The entity to map.</param>
    /// <returns>The mapped DTO.</returns>
    protected virtual Task<TGetOutputDto> MapToGetOutputDtoAsync(TEntity entity)
        => Task.FromResult(MapToGetOutputDto(entity));

    /// <summary>Maps an entity to the single-item DTO.</summary>
    /// <param name="entity">The entity to map.</param>
    /// <returns>The mapped DTO.</returns>
    protected virtual TGetOutputDto MapToGetOutputDto(TEntity entity)
        => Map<TEntity, TGetOutputDto>(entity);

    /// <summary>Maps list entities to list DTOs.</summary>
    /// <param name="entities">The entities to map.</param>
    /// <returns>The mapped DTOs.</returns>
    protected virtual async Task<List<TGetListOutputDto>> MapToGetListOutputDtosAsync(List<TEntity> entities)
    {
        var dtos = new List<TGetListOutputDto>(entities.Count);
        foreach (TEntity entity in entities)
        {
            dtos.Add(await MapToGetListOutputDtoAsync(entity));
        }

        return dtos;
    }

    /// <summary>Maps one entity to a list DTO asynchronously.</summary>
    /// <param name="entity">The entity to map.</param>
    /// <returns>The mapped DTO.</returns>
    protected virtual Task<TGetListOutputDto> MapToGetListOutputDtoAsync(TEntity entity)
        => Task.FromResult(MapToGetListOutputDto(entity));

    /// <summary>Maps one entity to a list DTO.</summary>
    /// <param name="entity">The entity to map.</param>
    /// <returns>The mapped DTO.</returns>
    protected virtual TGetListOutputDto MapToGetListOutputDto(TEntity entity)
        => Map<TEntity, TGetListOutputDto>(entity);
}
