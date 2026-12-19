using System.Diagnostics.Metrics;
using Motte.Diagnostics;

namespace Motte.EventBus.QuickSql;

/// <summary>Owns the observable backlog instruments and the active host probes feeding them.</summary>
internal static class MotteEventBusBacklogMetrics
{
    static readonly object Sync = new();
    static readonly List<WeakReference<MotteEventBusBacklogProbe>> Probes = [];

    // Created once when this type initializes, so listeners see one stable instrument for the process.
    static readonly ObservableGauge<long> OutboxPending = MotteDiagnostics.Meter.CreateObservableGauge(
        "motte.eventbus.outbox_pending",
        () => Observe(static probe => probe.CountOutboxPending()),
        description: "Pending rows in the outbox across the shared database and every database-per-tenant database.");

    static readonly ObservableGauge<long> InboxPending = MotteDiagnostics.Meter.CreateObservableGauge(
        "motte.eventbus.inbox_pending",
        () => Observe(static probe => probe.CountInboxPending()),
        description: "Pending rows in the inbox across the shared database and every database-per-tenant database.");

    internal static void Register(MotteEventBusBacklogProbe probe)
    {
        lock (Sync)
        {
            Prune();
            Probes.Add(new WeakReference<MotteEventBusBacklogProbe>(probe));
        }
    }

    internal static void Unregister(MotteEventBusBacklogProbe probe)
    {
        lock (Sync)
        {
            Prune();
            Probes.RemoveAll(reference => !reference.TryGetTarget(out var target) || ReferenceEquals(target, probe));
        }
    }

    static IEnumerable<Measurement<long>> Observe(Func<MotteEventBusBacklogProbe, long> read)
    {
        List<MotteEventBusBacklogProbe> active = [];
        lock (Sync)
        {
            Prune();
            foreach (var reference in Probes)
            {
                if (reference.TryGetTarget(out var probe))
                {
                    active.Add(probe);
                }
            }
        }

        foreach (var probe in active)
        {
            long value;
            try
            {
                value = read(probe);
            }
            catch
            {
                continue;
            }

            yield return new Measurement<long>(value);
        }
    }

    static void Prune() => Probes.RemoveAll(static reference => !reference.TryGetTarget(out _));
}
