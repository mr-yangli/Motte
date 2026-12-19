using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;

namespace Motte.Diagnostics;

/// <summary>
/// The framework's own trace source and meter, so an operator can see what Motte did without parsing logs.
/// </summary>
/// <remarks>
/// <para>
/// One named source for the whole family: hosts add <c>Motte</c> to their listener or exporter configuration
/// once, and a per-module source would only multiply what has to be spelled out in every deployment. Static
/// instances are deliberate — a meter that needs the container cannot be recorded from a constructor or a
/// static helper, which is where most of these events happen.
/// </para>
/// <para>
/// Tags stay low-cardinality by rule (§12.1 of the design doc): no tenant id, no user id, no route template,
/// no correlation id. Those belong on the log scope and the activity, where a cardinality explosion costs
/// storage instead of taking down a metric backend.
/// </para>
/// </remarks>
public static class MotteDiagnostics
{
    /// <summary>The name shared by the meter and the activity source, and what a host subscribes to.</summary>
    public const string Name = "Motte";

    static readonly string SourceVersion = typeof(MotteDiagnostics).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(MotteDiagnostics).Assembly.GetName().Version?.ToString()
        ?? "0.0.0";

    /// <summary>The meter every Motte instrument is created from.</summary>
    public static Meter Meter { get; } = new(Name, SourceVersion);

    /// <summary>The activity source for Motte's longer-running operations: migration runs, retention rounds.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name, SourceVersion);

    /// <summary>Completed work units, tagged <c>outcome</c> = <c>committed</c> or <c>aborted</c>; aborted covers both an explicit rollback and a disposal that never committed.</summary>
    public static Counter<long> UnitOfWorks { get; } = Meter.CreateCounter<long>(
        "motte.unit_of_work.completed",
        description: "Work units that reached an end, by outcome. A rising aborted share is the first hint of a write-path defect.");

    /// <summary>Versioned SQL scripts that finished applying, tagged <c>outcome=applied|failed</c>.</summary>
    public static Counter<long> SqlMigrations { get; } = Meter.CreateCounter<long>(
        "motte.sql_migration.applied",
        description: "SQL migration scripts the runner attempted, by outcome.");

    /// <summary>Wall-clock milliseconds per applied script.</summary>
    public static Histogram<double> SqlMigrationDuration { get; } = Meter.CreateHistogram<double>(
        "motte.sql_migration.duration",
        unit: "ms",
        description: "Time each SQL migration script took, so a deploy that stalls shows up as a shape change rather than a timeout.");

    /// <summary>Rows removed by retention, tagged with the participant's name.</summary>
    public static Counter<long> RetentionRemoved { get; } = Meter.CreateCounter<long>(
        "motte.retention.removed",
        description: "Rows deleted by retention participants, which is the only place Motte removes data on a schedule.");

    /// <summary>Tenant resolution outcomes, tagged <c>outcome=resolved|anonymous|rejected</c>.</summary>
    public static Counter<long> TenantResolutions { get; } = Meter.CreateCounter<long>(
        "motte.tenant.resolution",
        description: "Request tenant resolutions; a spike in rejected means callers are sending keys the store does not know.");

    /// <summary>Cross-tenant scopes entered, tagged <c>outcome=completed|failed|rejected</c> (rejected is the re-entry guard refusing a nested scope).</summary>
    public static Counter<long> CrossTenantScopes { get; } = Meter.CreateCounter<long>(
        "motte.cross_tenant.scope",
        description: "Uses of the one API that suspends tenant isolation. The retention round sweeps through it once per "
            + "target database, so the expected baseline scales with tenant count; the caller's purpose text is "
            + "deliberately not a tag because it is free-form and would carry unbounded cardinality into the metric backend.");

    /// <summary>Idempotency decisions, tagged <c>outcome=acquired|replayed|in_progress|conflict|missing_key|too_large|store_unavailable</c>.</summary>
    public static Counter<long> IdempotencyDecisions { get; } = Meter.CreateCounter<long>(
        "motte.idempotency.decision",
        description: "How a request holding an idempotency key ended: first run, replay of a stored response, a live "
            + "attempt being held, a key reused on a different request, or a refusal before the store was consulted.");

    /// <summary>Outbox dispatcher results, tagged <c>outcome=published|failed|abandoned</c>.</summary>
    public static Counter<long> IntegrationOutbox { get; } = Meter.CreateCounter<long>(
        "motte.eventbus.outbox",
        description: "Outbox rows the dispatcher attempted: confirmed and deleted, scheduled for retry, or abandoned after the attempt cap.");

    /// <summary>Inbox decisions and results, tagged <c>outcome=duplicate|processed|failed|discarded</c>.</summary>
    public static Counter<long> IntegrationInbox { get; } = Meter.CreateCounter<long>(
        "motte.eventbus.inbox",
        description: "Inbox outcomes: redeliveries rejected by message id, events processed, failed attempts rescheduled, or events discarded after the retry cap.");

    /// <summary>Broker delivery failure dispositions, tagged <c>outcome=retry|dead_letter|requeued</c>.</summary>
    public static Counter<long> IntegrationBrokerFailures { get; } = Meter.CreateCounter<long>(
        "motte.eventbus.broker_failure",
        description: "How the broker consumer disposed of a failed delivery: delayed retry queue, dead-letter queue, or immediate requeue.");

    /// <summary>Integration event stage durations in milliseconds, tagged <c>stage=outbox_publish|inbox_dispatch|broker_consume</c>.</summary>
    public static Histogram<double> IntegrationEventDuration { get; } = Meter.CreateHistogram<double>(
        "motte.eventbus.duration",
        unit: "ms",
        description: "Time each integration event stage took, so a stalled broker or handler shows up before retries pile up.");
}
