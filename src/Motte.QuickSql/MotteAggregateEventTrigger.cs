using Microsoft.Extensions.DependencyInjection;
using Motte.Domain.Entities;
using Motte.EventBus;

namespace Motte.QuickSql;

/// <summary>
/// Hands the events collected by aggregate roots to the registered event buses after the save succeeded.
/// </summary>
internal static class MotteAggregateEventTrigger
{
    public static async ValueTask TriggerAsync(
        IReadOnlyList<object> entities,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (entities.Count == 0)
        {
            return;
        }

        List<DomainEventRecord>? localRecords = null;
        List<DomainEventRecord>? distributedRecords = null;
        foreach (var entity in entities)
        {
            if (entity is not IGeneratesDomainEvents source)
            {
                continue;
            }

            foreach (var record in source.GetLocalEvents())
            {
                (localRecords ??= []).Add(record);
            }

            foreach (var record in source.GetDistributedEvents())
            {
                (distributedRecords ??= []).Add(record);
            }
        }

        if (localRecords is null && distributedRecords is null)
        {
            return;
        }

        IMotteEventBus? localBus = null;
        if (localRecords is { Count: > 0 })
        {
            foreach (var record in localRecords)
            {
                if (record.EventData is not IMotteDomainEvent)
                {
                    throw new InvalidOperationException(
                        $"An aggregate raised local event '{record.EventData.GetType().FullName}' which does not implement {nameof(IMotteDomainEvent)}.");
                }
            }

            localBus = services.GetService<IMotteEventBus>()
                ?? throw new InvalidOperationException(
                    "An aggregate raised a local domain event but IMotteEventBus is not registered. Add MotteEventBusModule to the module graph.");
        }

        IMotteIntegrationEventBus? integrationBus = null;
        if (distributedRecords is { Count: > 0 })
        {
            foreach (var record in distributedRecords)
            {
                if (record.EventData is not IMotteIntegrationEvent)
                {
                    throw new InvalidOperationException(
                        $"An aggregate raised integration event '{record.EventData.GetType().FullName}' which does not implement {nameof(IMotteIntegrationEvent)}.");
                }
            }

            integrationBus = services.GetService<IMotteIntegrationEventBus>()
                ?? throw new InvalidOperationException(
                    "An aggregate raised an integration event but IMotteIntegrationEventBus is not registered. Add MotteEventBusModule to the module graph.");
        }

        // Clear only after validation and bus resolution succeeded: a failed dispatch setup must not
        // silently discard events that a later retry could still deliver.
        foreach (var entity in entities)
        {
            if (entity is IGeneratesDomainEvents source)
            {
                source.ClearLocalEvents();
                source.ClearDistributedEvents();
            }
        }

        if (localRecords is { Count: > 0 } && localBus is not null)
        {
            foreach (var record in localRecords.OrderBy(static record => record.EventOrder))
            {
                await localBus.PublishAsync((IMotteDomainEvent)record.EventData, cancellationToken);
            }
        }

        if (distributedRecords is { Count: > 0 } && integrationBus is not null)
        {
            foreach (var record in distributedRecords.OrderBy(static record => record.EventOrder))
            {
                await integrationBus.PublishAsync((IMotteIntegrationEvent)record.EventData, cancellationToken);
            }
        }
    }
}
