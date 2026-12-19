using Microsoft.Extensions.DependencyInjection;

namespace Motte.MultiTenancy;

/// <summary>
/// Resolves a tenant id to the full <see cref="TenantInfo"/> registration so background paths can enter a
/// tenant scope without losing storage mode.
/// </summary>
/// <remarks>
/// <see cref="ICurrentTenant.Change(long?, string?, string?)"/> deliberately leaves storage mode and
/// connection string name empty, so a consumer that only knows the tenant id would route a
/// database-per-tenant record to the shared database. Resolve the record with <see cref="ResolveAsync"/>
/// first, then call <see cref="ICurrentTenant.Change(TenantInfo?)"/> synchronously in the calling flow —
/// never inside an async callee after an await, because an <c>AsyncLocal</c> write made there does not flow
/// back to the caller.
/// </remarks>
public static class MotteTenantScope
{
    /// <summary>
    /// Resolves <paramref name="tenantId"/> through the registered store, or returns <see langword="null"/>
    /// for the host (a <see langword="null"/> id).
    /// </summary>
    /// <exception cref="InvalidOperationException">The store knows no enabled tenant with this id.</exception>
    public static async ValueTask<TenantInfo?> ResolveAsync(
        IServiceProvider services,
        long? tenantId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (tenantId is null)
        {
            return null;
        }

        var store = services.GetService<ITenantStore>();
        if (store is null)
        {
            return new TenantInfo(tenantId.Value, string.Empty, string.Empty);
        }

        return await store.FindByIdAsync(tenantId.Value, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Tenant {tenantId.Value} is not registered or is disabled.");
    }
}
