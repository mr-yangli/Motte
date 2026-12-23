using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuickSql;
using QuickSql.Schema;
using Motte.MultiTenancy;

namespace Motte.QuickSql;

/// <summary>Registers QuickSql with the Motte data conventions applied per scope.</summary>
public static class MotteQuickSqlServiceCollectionExtensions
{
    /// <summary>
    /// Registers one scoped <see cref="QuickSqlOrm"/> for the application, using the host connection
    /// string for shared-database tenants and the tenant resolver for dedicated databases.
    /// </summary>
    /// <remarks>
    /// Call this once per provider. Motte appends its own AfterBuild step after the caller's
    /// configuration, so the conventions are applied on top of anything the host set on the builder.
    /// </remarks>
    [RequiresUnreferencedCode("QuickSql builds entity contracts and translates filter predicates reflectively on the default registration path.")]
    [RequiresDynamicCode("QuickSql compiles entity read and write delegates on the default registration path.")]
    public static IServiceCollection AddMotteQuickSqlOrm(
        this IServiceCollection services,
        DbKind kind,
        string connectionString,
        Action<QuickSqlOrmBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        AddDatabaseProbe(services);
        services.AddQuickSqlOrm(
            kind,
            provider => ResolveConnectionString(provider, connectionString),
            builder => Configure(builder, configure));
        ReplaceSchemaRegistry(services);
        return services;
    }

    /// <summary>Same registration with a host supplied connection string factory for the shared database.</summary>
    [RequiresUnreferencedCode("QuickSql builds entity contracts and translates filter predicates reflectively on the default registration path.")]
    [RequiresDynamicCode("QuickSql compiles entity read and write delegates on the default registration path.")]
    public static IServiceCollection AddMotteQuickSqlOrm(
        this IServiceCollection services,
        DbKind kind,
        Func<IServiceProvider, string> hostConnectionStringFactory,
        Action<QuickSqlOrmBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(hostConnectionStringFactory);

        AddDatabaseProbe(services);
        services.AddQuickSqlOrm(
            kind,
            provider => ResolveConnectionString(provider, hostConnectionStringFactory),
            builder => Configure(builder, configure));
        ReplaceSchemaRegistry(services);
        return services;
    }

    /// <summary>
    /// Contributes the readiness probe for this database. Scoped because the probe needs the scoped session, and
    /// additive because a host may register the ORM twice (shared plus per-tenant).
    /// </summary>
    static void AddDatabaseProbe(IServiceCollection services) => services.TryAddEnumerable(
        ServiceDescriptor.Scoped<Motte.Health.IMotteDependencyProbe, Health.MotteQuickSqlProbe>());

    static void Configure(QuickSqlOrmBuilder builder, Action<QuickSqlOrmBuilder>? configure)
    {
        configure?.Invoke(builder);
        builder.AfterBuild.Add(MotteQuickSqlConventions.Apply);
    }

    /// <summary>
    /// Replaces QuickSql's generated registry with the Motte wrapper that marks domain entity keys as
    /// application supplied.
    /// </summary>
    static void ReplaceSchemaRegistry(IServiceCollection services)
    {
        var index = -1;
        for (var candidate = services.Count - 1; candidate >= 0; candidate--)
        {
            if (services[candidate].ServiceType == typeof(IEntitySchemaRegistry))
            {
                index = candidate;
                break;
            }
        }

        if (index < 0 || services[index].ImplementationFactory is not { } factory)
        {
            return;
        }

        services.RemoveAt(index);
        services.AddSingleton<IEntitySchemaRegistry>(provider =>
            new MotteEntitySchemaRegistry((IEntitySchemaRegistry)factory(provider)));
    }

    static string ResolveConnectionString(IServiceProvider services, Func<IServiceProvider, string> hostFactory)
    {
        var tenant = services.GetService<ICurrentTenant>()?.Tenant;
        return tenant is null || tenant.IsSharedDatabase
            ? hostFactory(services)
            : RequireResolver(services).Resolve(tenant);
    }

    static string ResolveConnectionString(IServiceProvider services, string hostConnectionString)
    {
        var tenant = services.GetService<ICurrentTenant>()?.Tenant;
        return tenant is null || tenant.IsSharedDatabase
            ? hostConnectionString
            : RequireResolver(services).Resolve(tenant);
    }

    static ITenantConnectionStringResolver RequireResolver(IServiceProvider services)
        => services.GetService<ITenantConnectionStringResolver>()
            ?? throw new InvalidOperationException(
                "A DatabasePerTenant tenant was resolved but no ITenantConnectionStringResolver is registered; " +
                "register MotteQuickSqlModule or supply a resolver.");
}
