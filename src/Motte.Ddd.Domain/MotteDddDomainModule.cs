using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Data;
using Motte.Domain.Entities.Events;
using Motte.Domain.Entities.Events.Distributed;
using Motte.Modularity;

namespace Motte.Domain;

/// <summary>Composition marker for the domain building blocks.</summary>
[DependsOn(typeof(MotteDddDomainSharedModule), typeof(MotteDataModule))]
public sealed class MotteDddDomainModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Services.AddOptions<MotteDistributedEntityEventOptions>();
        context.Services.TryAddScoped<IEntityToEtoMapper, EntityToEtoMapper>();
        context.Services.TryAddScoped<IEntityChangeEventHelper, EntityChangeEventHelper>();
    }
}
