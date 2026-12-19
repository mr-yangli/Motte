using Microsoft.Extensions.DependencyInjection;

namespace Motte.EventBus;

/// <summary>Handler registration helpers.</summary>
public static class MotteEventBusServiceCollectionExtensions
{
    /// <summary>
    /// Registers a domain event handler for one event type. Multiple handlers for the same event run in
    /// registration order.
    /// </summary>
    public static IServiceCollection AddMotteDomainEventHandler<TEvent, THandler>(this IServiceCollection services)
        where TEvent : IMotteDomainEvent
        where THandler : class, IMotteDomainEventHandler<TEvent>
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddTransient<IMotteDomainEventHandler, THandler>();
        return services;
    }

    /// <summary>
    /// Registers an integration event handler for one event type. Multiple handlers for the same event run in
    /// registration order.
    /// </summary>
    public static IServiceCollection AddMotteIntegrationEventHandler<TEvent, THandler>(this IServiceCollection services)
        where TEvent : IMotteIntegrationEvent
        where THandler : class, IMotteIntegrationEventHandler<TEvent>
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IMotteIntegrationEventHandler<TEvent>, THandler>();
        return services;
    }
}
