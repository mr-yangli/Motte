using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Motte.Modularity;
using Motte.Options;

namespace Motte.EventBus.RabbitMq;

/// <summary>Replaces the local transport with RabbitMQ publishing and consumption.</summary>
[DependsOn(typeof(MotteEventBusModule))]
public sealed class MotteEventBusRabbitMqModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Bind<MotteRabbitMqOptions>(MotteRabbitMqOptions.SectionName)
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        context.Services.TryAddSingleton<RabbitMqIntegrationEventTransport>();
        context.Services.Replace(ServiceDescriptor.Singleton<IMotteEventTransport>(
            static provider => provider.GetRequiredService<RabbitMqIntegrationEventTransport>()));
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, RabbitMqIntegrationEventConsumerService>());
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<Motte.Health.IMotteDependencyProbe, MotteRabbitMqProbe>());
        context.Services.TryAddSingleton<RabbitMqDeadLetterReplayer>();
    }
}
