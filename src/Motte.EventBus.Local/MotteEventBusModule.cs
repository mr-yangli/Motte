using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Motte.Modularity;
using Motte.Options;
using Motte.Uow;

namespace Motte.EventBus;

/// <summary>Registers in-process domain event dispatch and the integration event bus with its local transport.</summary>
public sealed class MotteEventBusModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Bind<MotteEventBusOptions>()
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        // The index is handed the live collection and reads it on first dispatch, so it also covers the
        // handlers that modules and the host register after this one.
        context.Services.TryAddSingleton(new MotteDomainEventHandlerRegistry(context.Services));
        context.Services.TryAddSingleton(new MotteIntegrationEventHandlerRegistry(context.Services));

        // The manager is absent in a scope without persistence, which is a valid query-only use case.
        context.Services.TryAddScoped<IMotteEventBus>(static provider => new LocalEventBus(
            provider,
            provider.GetRequiredService<MotteDomainEventHandlerRegistry>(),
            provider.GetService<IMotteUnitOfWorkManager>()));

        var eventBusDescriptor = ServiceDescriptor.Scoped<IntegrationEventBus>(static provider => new IntegrationEventBus(
            provider,
            provider.GetRequiredService<MotteIntegrationEventHandlerRegistry>(),
            provider.GetRequiredService<IMotteEventTransport>(),
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<MotteEventBusOptions>>(),
            provider.GetService<Motte.MultiTenancy.ICurrentTenant>(),
            provider.GetService<Motte.Security.IMotteCorrelationIdProvider>(),
            provider.GetService<TimeProvider>(),
            provider.GetService<Microsoft.Extensions.Logging.ILogger<IntegrationEventBus>>()));
        context.Services.TryAdd(eventBusDescriptor);
        context.Services.TryAddScoped<IMotteIntegrationEventBus>(static provider => provider.GetRequiredService<IntegrationEventBus>());
        context.Services.TryAddScoped<IMotteIntegrationEventDispatcher>(static provider => provider.GetRequiredService<IntegrationEventBus>());
        context.Services.TryAddScoped<IMotteEventReceiver>(static provider => provider.GetRequiredService<IntegrationEventBus>());

        context.Services.TryAddSingleton<MotteLocalDeadLetterQueue>();
        context.Services.TryAddSingleton<LocalIntegrationEventTransport>();
        context.Services.TryAddSingleton<IMotteEventTransport>(static provider => provider.GetRequiredService<LocalIntegrationEventTransport>());
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LocalIntegrationEventHostedService>());
    }
}
