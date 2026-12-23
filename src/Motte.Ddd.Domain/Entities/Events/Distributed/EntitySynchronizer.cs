using Motte.Data;
using Motte.Domain.Repositories;
using Motte.EventBus;
using Motte.ObjectMapping;

namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>
/// Applies distributed entity change events to a local entity through a repository.
/// </summary>
/// <typeparam name="TEntity">Local entity type kept in sync.</typeparam>
/// <typeparam name="TSourceEntityEto">ETO carried by the incoming distributed events.</typeparam>
/// <remarks>
/// A derived synchronizer handles created, updated, and deleted ETOs: created and updated events insert or
/// update the local entity, and a delete event removes it. The entity mapper creates a missing row and the
/// entity updater changes an existing one, so both contracts are explicit and type checked.
/// </remarks>
public abstract class EntitySynchronizer<TEntity, TSourceEntityEto>
    : IMotteIntegrationEventHandler<EntityCreatedEto<TSourceEntityEto>>,
      IMotteIntegrationEventHandler<EntityUpdatedEto<TSourceEntityEto>>,
      IMotteIntegrationEventHandler<EntityDeletedEto<TSourceEntityEto>>
    where TEntity : class, IEntity
{
    /// <summary>Creates a synchronizer over a local repository.</summary>
    /// <param name="objectMapper">Mapper that creates a local entity from an ETO.</param>
    /// <param name="objectUpdater">Updater that copies ETO fields onto an existing local entity.</param>
    /// <param name="repository">Repository used to read and write the local entity.</param>
    protected EntitySynchronizer(
        IMotteObjectMapper<TSourceEntityEto, TEntity> objectMapper,
        IMotteObjectUpdater<TSourceEntityEto, TEntity> objectUpdater,
        IRepository<TEntity> repository)
    {
        ObjectMapper = objectMapper ?? throw new ArgumentNullException(nameof(objectMapper));
        ObjectUpdater = objectUpdater ?? throw new ArgumentNullException(nameof(objectUpdater));
        Repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    /// <summary>Gets the mapper that creates a local entity from an ETO.</summary>
    protected IMotteObjectMapper<TSourceEntityEto, TEntity> ObjectMapper { get; }

    /// <summary>Gets the updater that copies ETO fields onto an existing local entity.</summary>
    protected IMotteObjectUpdater<TSourceEntityEto, TEntity> ObjectUpdater { get; }

    /// <summary>Gets the repository used to read and write the local entity.</summary>
    protected IRepository<TEntity> Repository { get; }

    /// <summary>Gets or sets whether created-event synchronization is ignored.</summary>
    protected bool IgnoreEntityCreatedEvent { get; set; }

    /// <summary>Gets or sets whether updated-event synchronization is ignored.</summary>
    protected bool IgnoreEntityUpdatedEvent { get; set; }

    /// <summary>Gets or sets whether deleted-event synchronization is ignored.</summary>
    protected bool IgnoreEntityDeletedEvent { get; set; }

    // Implementing three closed handler contracts makes the inherited non-generic default members
    // ambiguous, so the non-generic surface is supplied once and dispatches by runtime event type.
    Type IMotteIntegrationEventHandler.EventType => typeof(EntityCreatedEto<TSourceEntityEto>);

    ValueTask IMotteIntegrationEventHandler.HandleAsync(object eventData, CancellationToken cancellationToken)
        => eventData switch
        {
            EntityCreatedEto<TSourceEntityEto> created => HandleAsync(created, cancellationToken),
            EntityUpdatedEto<TSourceEntityEto> updated => HandleAsync(updated, cancellationToken),
            EntityDeletedEto<TSourceEntityEto> deleted => HandleAsync(deleted, cancellationToken),
            _ => throw new InvalidOperationException(
                $"Entity synchronizer '{GetType().FullName}' does not handle '{eventData?.GetType().FullName}'."),
        };

    /// <inheritdoc />
    public virtual async ValueTask HandleAsync(
        EntityCreatedEto<TSourceEntityEto> eventData,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (!IgnoreEntityCreatedEvent && eventData.Entity is not null)
        {
            await TryCreateOrUpdateEntityAsync(eventData.Entity, cancellationToken);
        }
    }

    /// <inheritdoc />
    public virtual async ValueTask HandleAsync(
        EntityUpdatedEto<TSourceEntityEto> eventData,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (!IgnoreEntityUpdatedEvent && eventData.Entity is not null)
        {
            await TryCreateOrUpdateEntityAsync(eventData.Entity, cancellationToken);
        }
    }

    /// <inheritdoc />
    public virtual async ValueTask HandleAsync(
        EntityDeletedEto<TSourceEntityEto> eventData,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (!IgnoreEntityDeletedEvent && eventData.Entity is not null)
        {
            await TryDeleteEntityAsync(eventData.Entity, cancellationToken);
        }
    }

    /// <summary>Creates or updates the local entity from an incoming ETO.</summary>
    /// <param name="eto">Incoming ETO.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns><see langword="true"/> when the local entity changed.</returns>
    protected virtual async ValueTask<bool> TryCreateOrUpdateEntityAsync(
        TSourceEntityEto eto,
        CancellationToken cancellationToken)
    {
        var localEntity = await FindLocalEntityAsync(eto, cancellationToken);
        if (!await IsEtoNewerAsync(eto, localEntity, cancellationToken))
        {
            return false;
        }

        if (localEntity is null)
        {
            localEntity = await MapToEntityAsync(eto, cancellationToken);
            await Repository.InsertAsync(localEntity, autoSave: false, cancellationToken);
        }
        else
        {
            await MapToEntityAsync(eto, localEntity, cancellationToken);
            await Repository.UpdateAsync(localEntity, autoSave: false, cancellationToken);
        }

        return true;
    }

    /// <summary>Creates a new local entity from an incoming ETO.</summary>
    /// <param name="eto">Incoming ETO.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    protected virtual ValueTask<TEntity> MapToEntityAsync(TSourceEntityEto eto, CancellationToken cancellationToken)
        => ValueTask.FromResult(ObjectMapper.Map(eto));

    /// <summary>Updates an existing local entity from an incoming ETO.</summary>
    /// <param name="eto">Incoming ETO.</param>
    /// <param name="localEntity">Existing tracked entity.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    protected virtual ValueTask MapToEntityAsync(
        TSourceEntityEto eto,
        TEntity localEntity,
        CancellationToken cancellationToken)
    {
        ObjectUpdater.Map(eto, localEntity);
        return ValueTask.CompletedTask;
    }

    /// <summary>Deletes the local entity represented by an incoming ETO.</summary>
    /// <param name="eto">Incoming ETO.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns><see langword="true"/> when a local entity was deleted.</returns>
    protected virtual async ValueTask<bool> TryDeleteEntityAsync(
        TSourceEntityEto eto,
        CancellationToken cancellationToken)
    {
        var localEntity = await FindLocalEntityAsync(eto, cancellationToken);
        if (localEntity is null)
        {
            return false;
        }

        await Repository.DeleteAsync(localEntity, autoSave: true, cancellationToken);
        return true;
    }

    /// <summary>Finds the local entity represented by an incoming ETO.</summary>
    /// <param name="eto">Incoming ETO.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    protected abstract ValueTask<TEntity?> FindLocalEntityAsync(
        TSourceEntityEto eto,
        CancellationToken cancellationToken);

    /// <summary>Decides whether an incoming ETO is new enough to apply. The default accepts every ETO.</summary>
    /// <param name="eto">Incoming ETO.</param>
    /// <param name="localEntity">Existing local entity, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    protected virtual ValueTask<bool> IsEtoNewerAsync(
        TSourceEntityEto eto,
        TEntity? localEntity,
        CancellationToken cancellationToken)
        => ValueTask.FromResult(true);
}
