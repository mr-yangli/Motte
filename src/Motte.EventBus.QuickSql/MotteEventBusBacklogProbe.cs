using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuickSql;
using Motte.Diagnostics;
using Motte.MultiTenancy;
using Motte.QuickSql;

namespace Motte.EventBus.QuickSql;

/// <summary>Reports the pending outbox and inbox row counts as observable gauges while the host runs.</summary>
/// <remarks>
/// The count is summed over the shared database and every database-per-tenant target, because backlog in a
/// tenant database is just as stuck as backlog in the shared one. The callback runs synchronously when the
/// meter is collected; failures are swallowed by the metric layer so a transient database error never breaks
/// collection.
/// </remarks>
internal sealed class MotteEventBusBacklogProbe(
    IServiceScopeFactory scopeFactory,
    ILogger<MotteEventBusBacklogProbe>? logger) : IHostedService, IDisposable
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        MotteEventBusBacklogMetrics.Register(this);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        MotteEventBusBacklogMetrics.Unregister(this);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => MotteEventBusBacklogMetrics.Unregister(this);

    internal long CountOutboxPending()
        => CountPendingAsync<MotteEventOutboxRecord>(row => row.Status == MotteEventOutboxRecord.Pending, CancellationToken.None)
            .GetAwaiter().GetResult();

    internal long CountInboxPending()
        => CountPendingAsync<MotteEventInboxRecord>(row => row.Status == MotteEventInboxRecord.Pending, CancellationToken.None)
            .GetAwaiter().GetResult();

    async ValueTask<long> CountPendingAsync<T>(Expression<Func<T, bool>> pending, CancellationToken cancellationToken)
        where T : class
    {
        IReadOnlyList<TenantInfo?> targets;
        using (var resolverScope = scopeFactory.CreateScope())
        {
            targets = await MotteTenantDatabaseTargets.ResolveAsync(resolverScope.ServiceProvider, cancellationToken)
                .ConfigureAwait(false);
        }

        long total = 0;
        foreach (var target in targets)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                using var tenant = scope.ServiceProvider.GetService<ICurrentTenant>()?.Change(target);
                var orm = scope.ServiceProvider.GetRequiredService<QuickSqlOrm>();
                total += await orm.Select<T>().Where(pending).CountAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // An unreachable tenant database must not hide the backlog that is readable in the others.
                logger?.LogWarning(exception, "Event backlog gauge could not read one database target.");
            }
        }

        return total;
    }
}
