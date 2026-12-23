using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Data;
using Motte.EventBus;

namespace Motte.Domain.Entities.Events.Distributed;

/// <summary>Registers derived <see cref="EntitySynchronizer{TEntity, TSourceEntityEto}"/> handlers.</summary>
public static class MotteEntitySynchronizerServiceCollectionExtensions
{
    /// <summary>Registers a synchronizer for created, updated, and deleted ETOs.</summary>
    /// <typeparam name="TEntity">Local entity type kept in sync.</typeparam>
    /// <typeparam name="TSourceEntityEto">ETO carried by the incoming distributed events.</typeparam>
    /// <typeparam name="TSynchronizer">Concrete synchronizer implementation.</typeparam>
    /// <param name="services">Service collection to update.</param>
    public static IServiceCollection AddMotteEntitySynchronizer<TEntity, TSourceEntityEto, TSynchronizer>(
        this IServiceCollection services)
        where TEntity : class, IEntity
        where TSynchronizer : EntitySynchronizer<TEntity, TSourceEntityEto>
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddScoped<TSynchronizer>();
        services.AddScoped<IMotteIntegrationEventHandler<EntityCreatedEto<TSourceEntityEto>>, TSynchronizer>();
        services.AddScoped<IMotteIntegrationEventHandler<EntityUpdatedEto<TSourceEntityEto>>, TSynchronizer>();
        services.AddScoped<IMotteIntegrationEventHandler<EntityDeletedEto<TSourceEntityEto>>, TSynchronizer>();
        return services;
    }

    /// <summary>Registers a keyed synchronizer for created, updated, and deleted ETOs.</summary>
    /// <typeparam name="TEntity">Local entity type kept in sync.</typeparam>
    /// <typeparam name="TKey">Primary key type of the local entity and the incoming ETO.</typeparam>
    /// <typeparam name="TSourceEntityEto">ETO carried by the incoming distributed events.</typeparam>
    /// <typeparam name="TSynchronizer">Concrete synchronizer implementation.</typeparam>
    /// <param name="services">Service collection to update.</param>
    public static IServiceCollection AddMotteEntitySynchronizer<TEntity, TKey, TSourceEntityEto, TSynchronizer>(
        this IServiceCollection services)
        where TEntity : class, IEntity<TKey>
        where TSourceEntityEto : IEntityEto<TKey>
        where TSynchronizer : EntitySynchronizer<TEntity, TKey, TSourceEntityEto>
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddScoped<TSynchronizer>();
        services.AddScoped<IMotteIntegrationEventHandler<EntityCreatedEto<TSourceEntityEto>>, TSynchronizer>();
        services.AddScoped<IMotteIntegrationEventHandler<EntityUpdatedEto<TSourceEntityEto>>, TSynchronizer>();
        services.AddScoped<IMotteIntegrationEventHandler<EntityDeletedEto<TSourceEntityEto>>, TSynchronizer>();
        return services;
    }
}
