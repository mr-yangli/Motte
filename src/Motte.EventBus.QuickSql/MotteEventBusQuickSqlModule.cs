using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Motte.Modularity;
using Motte.QuickSql;

namespace Motte.EventBus.QuickSql;

/// <summary>
/// Registers the QuickSql outbox and inbox stores, their dispatchers, and the schema contribution.
/// </summary>
[DependsOn(typeof(MotteEventBusModule), typeof(MotteQuickSqlModule))]
public sealed class MotteEventBusQuickSqlModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Services.TryAddSingleton(TimeProvider.System);
        context.Services.TryAddScoped<IMotteIntegrationEventOutbox, MotteEventOutbox>();
        context.Services.TryAddScoped<IMotteIntegrationEventInbox, MotteEventInbox>();
        context.Services.TryAddSingleton<MotteEventOutboxRunner>();
        context.Services.TryAddSingleton<MotteEventInboxRunner>();
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, MotteEventOutboxService>());
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, MotteEventInboxService>());
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, MotteEventBusBacklogProbe>());
    }
}
