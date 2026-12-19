using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuickSql;
using Motte.Diagnostics;
using Motte.MultiTenancy;
using Motte.QuickSql;

namespace Motte.EventBus.QuickSql;

/// <summary>Publishes due outbox rows through the configured transport, one batch at a time.</summary>
/// <remarks>
/// A run holds the <c>eventbus:outbox</c> lease so several instances do not publish the same rows at once, and
/// deletes each row only after the transport confirmed the publish. A crash between confirmation and delete
/// causes a redelivery, which the inbox de-duplicates.
/// </remarks>
public sealed class MotteEventOutboxRunner(
    IServiceScopeFactory scopeFactory,
    IOptions<MotteEventBusOptions> options,
    TimeProvider timeProvider,
    ILogger<MotteEventOutboxRunner>? logger)
{
    const string LeaseName = "eventbus:outbox";
    const int MaxBatchesPerRun = 100;

    /// <summary>Publishes one pass of due outbox rows from the shared database and every tenant database.</summary>
    /// <returns>How many rows were published and removed.</returns>
    public async ValueTask<int> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<TenantInfo?> targets;
        using (var resolverScope = scopeFactory.CreateScope())
        {
            targets = await MotteTenantDatabaseTargets.ResolveAsync(resolverScope.ServiceProvider, cancellationToken)
                .ConfigureAwait(false);
        }

        var sent = 0;
        Exception? firstFailure = null;
        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var scope = scopeFactory.CreateScope();
                using var tenant = scope.ServiceProvider.GetService<ICurrentTenant>()?.Change(target);
                sent += await RunTargetAsync(scope.ServiceProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // One unreachable tenant database must not stop the rows of every other database from running.
                logger?.LogError(exception, "Outbox dispatch failed for a database target; the other targets still run.");
                firstFailure ??= exception;
            }
        }

        if (firstFailure is not null)
        {
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        return sent;
    }

    async ValueTask<int> RunTargetAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var gate = services.GetService<IMotteRetentionGate>();
        MotteRetentionPermit? permit = null;
        if (gate is not null)
        {
            permit = await gate.TryAcquireAsync(LeaseName, options.Value.DispatcherLeaseDuration, cancellationToken).ConfigureAwait(false);
            if (permit is null)
            {
                return 0;
            }
        }

        try
        {
            var orm = services.GetRequiredService<QuickSqlOrm>();
            var transport = services.GetRequiredService<IMotteEventTransport>();
            var sent = 0;
            for (var batchIndex = 0; batchIndex < MaxBatchesPerRun; batchIndex++)
            {
                var now = timeProvider.GetUtcNow().UtcDateTime;
                var rows = await orm.Select<MotteEventOutboxRecord>()
                    .Where(row => row.Status == MotteEventOutboxRecord.Pending && row.NextAttemptAt <= now)
                    .OrderBy(row => row.NextAttemptAt)
                    .Take(options.Value.OutboxBatchSize)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (rows.Count == 0)
                {
                    break;
                }

                var hadFailure = false;
                foreach (var row in rows)
                {
                    var started = Stopwatch.GetTimestamp();
                    try
                    {
                        await transport.PublishAsync(ToEnvelope(row), cancellationToken).ConfigureAwait(false);
                        await orm.Delete<MotteEventOutboxRecord>()
                            .Where(candidate => candidate.MessageId == row.MessageId)
                            .ExecuteAffrowsAsync(cancellationToken)
                            .ConfigureAwait(false);
                        sent++;
                        MotteDiagnostics.IntegrationOutbox.Add(1, new KeyValuePair<string, object?>("outcome", "published"));
                        RecordDuration(started, "outbox_publish");
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        hadFailure = true;
                        var abandoned = await RecordFailureAsync(orm, row, exception, cancellationToken).ConfigureAwait(false);
                        MotteDiagnostics.IntegrationOutbox.Add(
                            1, new KeyValuePair<string, object?>("outcome", abandoned ? "abandoned" : "failed"));
                        RecordDuration(started, "outbox_publish");
                    }
                }

                // A failing batch always ends the pass, so a zero retry delay cannot make the same rows race
                // through the remaining batch budget in one run.
                if (hadFailure || rows.Count < options.Value.OutboxBatchSize)
                {
                    break;
                }
            }

            return sent;
        }
        finally
        {
            if (gate is not null && permit is not null)
            {
                try
                {
                    await gate.ReleaseAsync(permit, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception releaseFailure)
                {
                    // The lease expires on its own; a failed early release must not hide the pass outcome.
                    logger?.LogWarning(
                        releaseFailure,
                        "The outbox dispatcher lease could not be released early. It expires at the end of its window.");
                }
            }
        }
    }

    async ValueTask<bool> RecordFailureAsync(
        QuickSqlOrm orm,
        MotteEventOutboxRecord row,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var attempts = row.Attempts + 1;
        var abandoned = attempts >= options.Value.OutboxMaxAttempts;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var next = now + Backoff(options.Value.OutboxRetryDelay, attempts);
        await orm.Update<MotteEventOutboxRecord>()
            .Set(record => record.Attempts, attempts)
            .Set(record => record.Status, abandoned ? MotteEventOutboxRecord.Abandoned : MotteEventOutboxRecord.Pending)
            .Set(record => record.NextAttemptAt, abandoned ? row.NextAttemptAt : next)
            .Where(record => record.MessageId == row.MessageId)
            .ExecuteAffrowsAsync(cancellationToken)
            .ConfigureAwait(false);
        if (abandoned)
        {
            logger?.LogError(
                exception,
                "Outbox event {EventName} ({MessageId}) was abandoned after {Attempts} attempt(s).",
                row.EventName,
                row.MessageId,
                attempts);
        }
        else
        {
            logger?.LogWarning(
                exception,
                "Outbox publish of {EventName} ({MessageId}) failed (attempt {Attempts}); next try at {NextAttemptAt:o}.",
                row.EventName,
                row.MessageId,
                attempts,
                next);
        }

        return abandoned;
    }

    internal static void RecordDuration(long started, string stage) =>
        MotteDiagnostics.IntegrationEventDuration.Record(
            Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            new KeyValuePair<string, object?>("stage", stage));

    internal static TimeSpan Backoff(TimeSpan baseDelay, int failures)
    {
        var multiplier = Math.Pow(2, Math.Min(Math.Max(failures - 1, 0), 20));
        var ticks = Math.Min(TimeSpan.FromDays(1).Ticks, baseDelay.Ticks * multiplier);
        return TimeSpan.FromTicks((long)ticks);
    }

    static MotteEventEnvelope ToEnvelope(MotteEventOutboxRecord row) => new()
    {
        MessageId = row.MessageId,
        EventName = row.EventName,
        EventVersion = row.EventVersion,
        Payload = row.Payload,
        TenantId = row.TenantId,
        CorrelationId = row.CorrelationId,
        CausationId = row.CausationId,
        OccurredAtUtc = row.OccurredAtUtc,
    };
}
