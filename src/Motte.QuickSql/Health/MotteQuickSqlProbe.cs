using QuickSql;
using Motte.Conventions;
using Motte.Health;
using Motte.Results;

namespace Motte.QuickSql.Health;

/// <summary>
/// One round trip on the application's own session, so readiness says this host can actually reach its database.
/// </summary>
/// <remarks>
/// <para>
/// Deliberately a trivial statement rather than a schema or version read: a probe runs on every load-balancer
/// poll, and §12.3 forbids expensive work there.
/// </para>
/// <para>
/// Discovery is switched off because the module graph pulls this assembly in even for hosts that configure no
/// database, and a probe whose <see cref="QuickSqlOrm"/> cannot be constructed turns readiness into an
/// exception. <c>AddMotteQuickSqlOrm</c> registers it at the point the dependency exists.
/// </para>
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteQuickSqlProbe(QuickSqlOrm orm) : IMotteDependencyProbe
{
    /// <inheritdoc />
    public string Name => "quicksql";

    /// <inheritdoc />
    public async ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            await orm.Ado.ExecuteScalarAsync("SELECT 1", null, cancellationToken).ConfigureAwait(false);
            return MotteResult.Success();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The driver's text often carries the host and port; the wire only needs to say it is down.
            return MotteResult.Failure(new MotteError("Health.DatabaseUnavailable", "The database did not answer."));
        }
    }
}
