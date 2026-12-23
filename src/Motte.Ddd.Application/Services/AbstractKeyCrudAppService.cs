using Motte.Application.Dtos;
using Motte.Data;
using Motte.Domain.Entities;
using Motte.Domain.Repositories;

namespace Motte.Application.Services;

/// <summary>Base CRUD application service over an entity identified by a key.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TEntityDto">The DTO type returned for a single entity.</typeparam>
/// <typeparam name="TListDto">The DTO type returned for list items.</typeparam>
/// <typeparam name="TKey">The entity key type.</typeparam>
/// <typeparam name="TQueryInput">The list query input type.</typeparam>
/// <typeparam name="TCreateInput">The create input type.</typeparam>
/// <typeparam name="TUpdateInput">The update input type.</typeparam>
/// <param name="repository">Key-free repository used for persistence.</param>
/// <param name="services">Scoped service provider.</param>
public abstract class AbstractKeyCrudAppService<
    TEntity,
    TEntityDto,
    TListDto,
    TKey,
    TQueryInput,
    TCreateInput,
    TUpdateInput>(
    IRepository<TEntity> repository,
    IServiceProvider services)
    : AbstractKeyReadOnlyAppService<TEntity, TEntityDto, TListDto, TKey, TQueryInput>(repository, services),
        ICrudAppService<TEntityDto, TListDto, TKey, TQueryInput, TCreateInput, TUpdateInput>
    where TEntity : class, IEntity<TKey>
{
    /// <summary>Gets the repository used for writes.</summary>
    protected IRepository<TEntity> Repository => repository;

    /// <summary>Gets or sets the permission policy for creating an entity.</summary>
    protected virtual string? CreatePolicyName { get; set; }

    /// <summary>Gets or sets the permission policy for updating an entity.</summary>
    protected virtual string? UpdatePolicyName { get; set; }

    /// <summary>Gets or sets the permission policy for deleting an entity.</summary>
    protected virtual string? DeletePolicyName { get; set; }

    /// <inheritdoc />
    public virtual async Task<TKey> CreateAsync(TCreateInput input)
    {
        await CheckCreatePolicyAsync();

        TEntity entity = await MapToEntityAsync(input);

        await Repository.InsertAsync(entity, autoSave: true);

        return entity.Id;
    }

    /// <inheritdoc />
    public virtual async Task UpdateAsync(TKey id, TUpdateInput input)
    {
        await CheckUpdatePolicyAsync();

        TEntity entity = await GetEntityAsync(id);
        await MapToEntityAsync(input, entity);
        await Repository.UpdateAsync(entity, autoSave: true);
    }

    /// <inheritdoc />
    public virtual async Task DeleteAsync(TKey id)
    {
        await CheckDeletePolicyAsync();

        await DeleteByIdAsync(id);
    }

    /// <summary>Deletes an entity identified by its key.</summary>
    /// <param name="id">The entity key.</param>
    /// <returns>A task that completes when the entity is deleted.</returns>
    protected abstract ValueTask DeleteByIdAsync(TKey id);

    /// <summary>Checks the create policy.</summary>
    /// <returns>A task that completes when access is granted.</returns>
    protected virtual Task CheckCreatePolicyAsync() => CheckPolicyAsync(CreatePolicyName);

    /// <summary>Checks the update policy.</summary>
    /// <returns>A task that completes when access is granted.</returns>
    protected virtual Task CheckUpdatePolicyAsync() => CheckPolicyAsync(UpdatePolicyName);

    /// <summary>Checks the delete policy.</summary>
    /// <returns>A task that completes when access is granted.</returns>
    protected virtual Task CheckDeletePolicyAsync() => CheckPolicyAsync(DeletePolicyName);

    /// <summary>Maps create input to a new entity asynchronously.</summary>
    /// <param name="createInput">The create input.</param>
    /// <returns>The mapped entity.</returns>
    protected virtual Task<TEntity> MapToEntityAsync(TCreateInput createInput)
        => Task.FromResult(MapToEntity(createInput));

    /// <summary>Maps create input to a new entity and assigns an application key when needed.</summary>
    /// <param name="createInput">The create input.</param>
    /// <returns>The mapped entity.</returns>
    protected virtual TEntity MapToEntity(TCreateInput createInput)
    {
        var entity = Map<TCreateInput, TEntity>(createInput);
        SetIdEntityId(entity);
        return entity;
    }

    /// <summary>Assigns a generated identifier to a new entity whose key is still unset.</summary>
    /// <param name="entity">The entity to assign a key to.</param>
    protected virtual void SetIdEntityId(TEntity entity)
    {
        if (entity is IEntity<long> entityWithLongId && entityWithLongId.Id == default)
        {
            EntityHelper.TrySetId(
                entityWithLongId,
                () => IdGenerator.NextId(),
                checkForDisableIdGenerationAttribute: true);
        }
    }

    /// <summary>Maps update input onto an existing entity asynchronously.</summary>
    /// <param name="updateInput">The update input.</param>
    /// <param name="entity">The tracked entity to update.</param>
    /// <returns>A task that completes after mapping.</returns>
    protected virtual Task MapToEntityAsync(TUpdateInput updateInput, TEntity entity)
    {
        MapToEntity(updateInput, entity);
        return Task.CompletedTask;
    }

    /// <summary>Maps update input onto an existing entity.</summary>
    /// <param name="updateInput">The update input.</param>
    /// <param name="entity">The tracked entity to update.</param>
    protected virtual void MapToEntity(TUpdateInput updateInput, TEntity entity)
        => Map(updateInput, entity);
}
