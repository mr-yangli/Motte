using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Motte.Data;
using Motte.Domain.Entities.Events.Distributed;
using Motte.EventBus;

namespace Motte.Domain.Entities.Events;

/// <summary>
/// Publishes local entity change events and, for selected entity types, distributed entity change events.
/// </summary>
/// <remarks>
/// Local events always use the current scope's <see cref="IMotteEventBus"/> when one is registered, so
/// handlers join the active unit of work and its transaction. Distributed events are only considered when
/// the entity type matches <see cref="MotteDistributedEntityEventOptions.AutoEventSelectors"/> and not
/// <see cref="MotteDistributedEntityEventOptions.IgnoredEventSelectors"/>; the ETO comes from
/// <see cref="IEntityToEtoMapper"/> and is published through <see cref="IMotteIntegrationEventBus"/>.
/// </remarks>
public sealed class EntityChangeEventHelper(
    IOptions<MotteDistributedEntityEventOptions> distributedEntityEventOptions,
    IEntityToEtoMapper entityToEtoMapper,
    IServiceProvider services) : IEntityChangeEventHelper
{
    static readonly ConcurrentDictionary<(Type Definition, Type Argument), Type> ClosedEventTypes = new();

    MotteDistributedEntityEventOptions DistributedEntityEventOptions => distributedEntityEventOptions.Value;

    /// <inheritdoc />
    public ValueTask PublishEntityCreatedEventAsync(object entity, CancellationToken cancellationToken = default)
        => PublishAsync(
            entity,
            typeof(EntityCreatedEventData<>),
            typeof(EntityCreatedEto<>),
            cancellationToken);

    /// <inheritdoc />
    public ValueTask PublishEntityUpdatedEventAsync(object entity, CancellationToken cancellationToken = default)
        => PublishAsync(
            entity,
            typeof(EntityUpdatedEventData<>),
            typeof(EntityUpdatedEto<>),
            cancellationToken);

    /// <inheritdoc />
    public ValueTask PublishEntityDeletedEventAsync(object entity, CancellationToken cancellationToken = default)
        => PublishAsync(
            entity,
            typeof(EntityDeletedEventData<>),
            typeof(EntityDeletedEto<>),
            cancellationToken);

    async ValueTask PublishAsync(
        object entity,
        Type localEventDefinition,
        Type distributedEventDefinition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (services.GetService<IMotteEventBus>() is { } localEventBus)
        {
            var localEventType = CloseEventType(localEventDefinition, entity.GetType());
            var localEvent = Activator.CreateInstance(localEventType, entity)
                ?? throw new InvalidOperationException(
                    $"Could not create entity change event '{localEventType.FullName}'.");
            await localEventBus.PublishAsync((IMotteDomainEvent)localEvent, cancellationToken);
        }

        if (!ShouldPublishDistributedEvent(entity))
        {
            return;
        }

        var eto = entityToEtoMapper.Map(entity);
        if (eto is null)
        {
            return;
        }

        var integrationEventBus = services.GetService<IMotteIntegrationEventBus>()
            ?? throw new InvalidOperationException(
                $"Entity type '{entity.GetType().FullName}' matched automatic distributed entity event selectors "
                + "but IMotteIntegrationEventBus is not registered. Add MotteEventBusModule to the module graph.");

        var distributedEventType = CloseEventType(distributedEventDefinition, eto.GetType());
        var distributedEvent = Activator.CreateInstance(distributedEventType, eto)
            ?? throw new InvalidOperationException(
                $"Could not create distributed entity event '{distributedEventType.FullName}'.");
        await integrationEventBus.PublishAsync((IMotteIntegrationEvent)distributedEvent, cancellationToken);
    }

    bool ShouldPublishDistributedEvent(object entity)
    {
        if (entity is not IEntity)
        {
            return false;
        }

        var options = DistributedEntityEventOptions;
        var entityType = entity.GetType();
        return !options.IgnoredEventSelectors.IsMatch(entityType)
            && options.AutoEventSelectors.IsMatch(entityType);
    }

    static Type CloseEventType(Type definition, Type argument)
        => ClosedEventTypes.GetOrAdd(
            (definition, argument),
            static key => key.Definition.MakeGenericType(key.Argument));
}
