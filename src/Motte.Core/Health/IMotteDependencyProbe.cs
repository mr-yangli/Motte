using Microsoft.Extensions.DependencyInjection;
using Motte.Conventions;
using Motte.Results;

namespace Motte.Health;

/// <summary>
/// One dependency a Motte host can be asked about: the database, the cache, or anything else a module owns.
/// </summary>
/// <remarks>
/// <para>
/// Probes are contributed rather than listed so a host that installs <c>Motte.Caching.QuickRedis</c> is asked
/// about Redis and one that does not is not — an optional provider must never block readiness for an
/// application that never opted into it. Registration comes from the convention scan like every other
/// contributor, with one exception: a probe for a dependency the host may reference without configuring is
/// marked <c>MotteRegisterServices(Ignore = true)</c> and registered together with that dependency, because
/// the scan collects by assembly closure. The QuickSql and QuickRedis probes are registered that way.
/// </para>
/// <para>
/// The contract returns a <see cref="MotteResult"/> instead of throwing so the caller decides what a failure
/// looks like on the wire. Keep the returned <see cref="MotteError"/> free of connection strings, server
/// versions and driver stacks: the HTTP surface exposes only the probe name and a status, and the detail
/// belongs in the host's log.
/// </para>
/// </remarks>
[MotteCollectionContract(ServiceLifetime.Scoped)]
public interface IMotteDependencyProbe
{
    /// <summary>Stable, human-readable identifier shown by the readiness response; never contains secrets.</summary>
    string Name { get; }

    /// <summary>
    /// Reaches the dependency once and returns quickly. A probe must not mutate, seed, migrate or retry
    /// exhaustively — deployment tooling owns that, and a probe that writes turns a load balancer poll into
    /// work.
    /// </summary>
    ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken);
}
