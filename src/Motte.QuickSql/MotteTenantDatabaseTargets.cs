using Microsoft.Extensions.DependencyInjection;
using Motte.MultiTenancy;

namespace Motte.QuickSql;

/// <summary>Lists the databases a host-side sweep has to reach: the shared database, then every tenant on its own.</summary>
/// <remarks>
/// A host without a tenant registry routes every row to one database, so the list is just the shared target.
/// Connection routing happens while the scoped ORM is built, so callers change the current tenant to each
/// returned entry before resolving their ORM.
/// </remarks>
public static class MotteTenantDatabaseTargets
{
    /// <summary>Returns the shared-database target first, followed by each database-per-tenant tenant.</summary>
    public static async ValueTask<IReadOnlyList<TenantInfo?>> ResolveAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        var store = services.GetService<ITenantStore>();
        if (store is null)
        {
            return [null];
        }

        List<TenantInfo?> targets = [null];
        foreach (var tenant in await store.GetListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!tenant.IsSharedDatabase)
            {
                targets.Add(tenant);
            }
        }

        return targets;
    }
}
