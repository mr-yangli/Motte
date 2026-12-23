using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Motte.MultiTenancy;
using Motte.Security;
using Motte.Uow;

namespace Motte.EventBus;

/// <summary>
/// The integration event bus: builds envelopes, routes publishes through the outbox when one joins the unit
/// of work, and dispatches received events to the registered handlers.
/// </summary>
public sealed class IntegrationEventBus(
    IServiceProvider services,
    MotteIntegrationEventHandlerRegistry registry,
    IMotteEventTransport transport,
    IOptions<MotteEventBusOptions> options,
    ICurrentTenant? currentTenant,
    IMotteCorrelationIdProvider? correlationIdProvider,
    TimeProvider? timeProvider,
    ILogger<IntegrationEventBus>? logger)
    : IMotteIntegrationEventBus, IMotteIntegrationEventDispatcher, IMotteEventReceiver
{
    readonly Dictionary<int, IMotteIntegrationEventHandler> _instances = [];
    readonly Dictionary<Type, IReadOnlyList<IMotteIntegrationEventHandler>> _handlers = [];

    /// <inheritdoc />
    public ValueTask PublishAsync<TEvent>(TEvent eventData, CancellationToken cancellationToken = default)
        where TEvent : IMotteIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(eventData);
        return PublishCoreAsync(eventData, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask PublishAsync(IMotteIntegrationEvent eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        return PublishCoreAsync(eventData, cancellationToken);
    }

    async ValueTask PublishCoreAsync(IMotteIntegrationEvent eventData, CancellationToken cancellationToken)
    {
        var eventType = eventData.GetType();
        var now = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var envelope = new MotteEventEnvelope
        {
            MessageId = Guid.NewGuid().ToString("N"),
            EventName = MotteIntegrationEventName.For(eventType),
            EventVersion = MotteIntegrationEventName.CurrentVersion,
            Payload = MotteEventJson.SerializePayload(eventData, eventType),
            TenantId = currentTenant?.Tenant?.Id,
            CorrelationId = correlationIdProvider?.CorrelationId,
            OccurredAtUtc = now,
        };

        var unitOfWork = services.GetService<IMotteUnitOfWorkManager>()?.Current;
        if (options.Value.UseOutbox
            && unitOfWork is not null
            && services.GetService<IMotteIntegrationEventOutbox>() is { } outbox)
        {
            await outbox.EnqueueAsync(envelope, cancellationToken);
            return;
        }

        if (unitOfWork is { Options.IsTransactional: true })
        {
            // Without an outbox the transport is the only delivery path, but publishing before commit
            // would leak events from a transaction that later rolls back.
            unitOfWork.AddPostCommit(async token => await transport.PublishAsync(envelope, token));
            return;
        }

        await transport.PublishAsync(envelope, cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask ReceiveAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        IDisposable? tenantScope;
        if (currentTenant is null)
        {
            tenantScope = null;
        }
        else
        {
            var tenant = await MotteTenantScope.ResolveAsync(services, envelope.TenantId, cancellationToken);
            tenantScope = currentTenant.Change(tenant);
        }

        IDisposable? correlationScope = envelope.CorrelationId is { Length: > 0 }
            ? correlationIdProvider?.Change(envelope.CorrelationId)
            : null;
        try
        {
            if (options.Value.InboxEnabled && services.GetService<IMotteIntegrationEventInbox>() is { } inbox)
            {
                await inbox.EnqueueAsync(envelope, cancellationToken);
                return;
            }

            await DispatchAsync(envelope, cancellationToken);
        }
        finally
        {
            correlationScope?.Dispose();
            tenantScope?.Dispose();
        }
    }

    /// <inheritdoc />
    public async ValueTask DispatchAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var eventType = MotteIntegrationEventTypeResolver.Resolve(envelope.EventName, registry);
        if (eventType is null)
        {
            // Another service published an event this application has no handler for; acknowledging it is
            // the correct outcome for a shared exchange.
            logger?.LogDebug("Ignoring integration event {EventName}: no handler or type is known for it.", envelope.EventName);
            return;
        }

        var eventData = MotteEventJson.DeserializePayload(envelope.Payload, eventType);

        foreach (var handler in ResolveHandlers(eventType))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await handler.HandleAsync(eventData, cancellationToken);
        }
    }

    IReadOnlyList<IMotteIntegrationEventHandler> ResolveHandlers(Type eventType)
    {
        if (_handlers.TryGetValue(eventType, out var cached))
        {
            return cached;
        }

        List<IMotteIntegrationEventHandler>? matched = null;
        foreach (var candidate in registry.For(eventType))
        {
            if (!_instances.TryGetValue(candidate.Order, out var handler))
            {
                _instances[candidate.Order] = handler = (IMotteIntegrationEventHandler)candidate.Activate(services, null);
            }

            if (candidate.EventType is null && !handler.EventType.IsAssignableFrom(eventType))
            {
                continue;
            }

            (matched ??= []).Add(handler);
        }

        if (matched is null && logger is not null && !registry.IsEmpty)
        {
            logger.LogDebug("No integration event handler is registered for {EventType}.", eventType.FullName);
        }

        IReadOnlyList<IMotteIntegrationEventHandler> resolved = matched is null ? [] : matched;
        _handlers[eventType] = resolved;
        return resolved;
    }
}
