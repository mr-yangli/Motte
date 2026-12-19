using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuickSql;
using Motte.Diagnostics;
using Motte.MultiTenancy;
using Motte.QuickSql;
using Motte.Security;
using Motte.Uow;

namespace Motte.EventBus.QuickSql;

/// <summary>Processes due inbox rows in their own scope and unit of work, with bounded retries.</summary>
/// <remarks>
/// The inbox row and the handler's business writes commit together only when the row is marked processed;
/// a failure rolls the business writes back and schedules a later retry, and an event that exhausts its
/// retries is marked discarded instead of retrying forever.
/// </remarks>
public sealed class MotteEventInboxRunner(
    IServiceScopeFactory scopeFactory,
    IOptions<MotteEventBusOptions> options,
    TimeProvider timeProvider,
    ILogger<MotteEventInboxRunner>? logger)
{
    const string LeaseName = "eventbus:inbox";
    const int MaxBatchesPerRun = 100;

    /// <summary>Processes one pass of due inbox rows from the shared database and every tenant database.</summary>
    /// <returns>How many rows were processed, discarded, or rescheduled.</returns>
    public async ValueTask<int> RunOnceAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<TenantInfo?> targets;
        using (var resolverScope = scopeFactory.CreateScope())
        {
            targets = await MotteTenantDatabaseTargets.ResolveAsync(resolverScope.ServiceProvider, cancellationToken)
                .ConfigureAwait(false);
        }

        var handled = 0;
        Exception? firstFailure = null;
        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var scope = scopeFactory.CreateScope();
                using var tenant = scope.ServiceProvider.GetService<ICurrentTenant>()?.Change(target);
                handled += await RunTargetAsync(scope.ServiceProvider, target, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // One unreachable tenant database must not stop the rows of every other database from running.
                logger?.LogError(exception, "Inbox processing failed for a database target; the other targets still run.");
                firstFailure ??= exception;
            }
        }

        if (firstFailure is not null)
        {
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        return handled;
    }

    async ValueTask<int> RunTargetAsync(
        IServiceProvider services,
        TenantInfo? target,
        CancellationToken cancellationToken)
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
            var handled = 0;
            for (var batchIndex = 0; batchIndex < MaxBatchesPerRun; batchIndex++)
            {
                var now = timeProvider.GetUtcNow().UtcDateTime;
                var rows = await orm.Select<MotteEventInboxRecord>()
                    .Where(row => row.Status == MotteEventInboxRecord.Pending && row.NextAttemptAt <= now)
                    .OrderBy(row => row.NextAttemptAt)
                    .Take(options.Value.InboxBatchSize)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (rows.Count == 0)
                {
                    break;
                }

                var allSucceeded = true;
                foreach (var row in rows)
                {
                    if (!await ProcessOneAsync(row, target, cancellationToken).ConfigureAwait(false))
                    {
                        allSucceeded = false;
                    }

                    handled++;
                }

                // A failing batch always ends the pass, so a zero retry delay cannot make the same rows race
                // through the remaining batch budget in one run.
                if (!allSucceeded || rows.Count < options.Value.InboxBatchSize)
                {
                    break;
                }
            }

            return handled;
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
                        "The inbox dispatcher lease could not be released early. It expires at the end of its window.");
                }
            }
        }
    }

    async ValueTask<bool> ProcessOneAsync(MotteEventInboxRecord row, TenantInfo? target, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var tenantId = target?.Id ?? row.TenantId;
        var envelope = ToEnvelope(row, tenantId);
        var started = Stopwatch.GetTimestamp();
        try
        {
            await using var messageScope = scopeFactory.CreateAsyncScope();
            var services = messageScope.ServiceProvider;
            var tenantInfo = target ?? await MotteTenantScope.ResolveAsync(services, tenantId, cancellationToken).ConfigureAwait(false);
            using var tenantScope = services.GetService<ICurrentTenant>()?.Change(tenantInfo);
            using var correlationScope = row.CorrelationId is { Length: > 0 }
                ? services.GetService<IMotteCorrelationIdProvider>()?.Change(row.CorrelationId)
                : null;

            var manager = services.GetService<IMotteUnitOfWorkManager>()
                ?? throw new InvalidOperationException("Inbox processing requires an IMotteUnitOfWorkManager.");
            await using var unitOfWork = await manager.BeginAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var dispatcher = services.GetRequiredService<IMotteIntegrationEventDispatcher>();
            await dispatcher.DispatchAsync(envelope, cancellationToken).ConfigureAwait(false);

            var orm = services.GetRequiredService<QuickSqlOrm>();
            await orm.Update<MotteEventInboxRecord>()
                .Set(record => record.Status, MotteEventInboxRecord.Processed)
                .Set(record => record.CompletedAtUtc, now)
                .Where(record => record.MessageId == row.MessageId && record.Status == MotteEventInboxRecord.Pending)
                .ExecuteAffrowsAsync(cancellationToken)
                .ConfigureAwait(false);
            await unitOfWork.CommitAsync(cancellationToken).ConfigureAwait(false);
            MotteDiagnostics.IntegrationInbox.Add(1, new KeyValuePair<string, object?>("outcome", "processed"));
            MotteEventOutboxRunner.RecordDuration(started, "inbox_dispatch");
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var discarded = await RecordFailureAsync(row, exception, now, target, tenantId, cancellationToken).ConfigureAwait(false);
            MotteDiagnostics.IntegrationInbox.Add(
                1, new KeyValuePair<string, object?>("outcome", discarded ? "discarded" : "failed"));
            MotteEventOutboxRunner.RecordDuration(started, "inbox_dispatch");
            return false;
        }
    }

    async ValueTask<bool> RecordFailureAsync(
        MotteEventInboxRecord row,
        Exception exception,
        DateTime now,
        TenantInfo? target,
        long? tenantId,
        CancellationToken cancellationToken)
    {
        using var retryScope = scopeFactory.CreateScope();
        TenantInfo? retryTenant = target;
        if (retryTenant is null)
        {
            try
            {
                retryTenant = await MotteTenantScope.ResolveAsync(retryScope.ServiceProvider, tenantId, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // The row still lives in the shared database; recording the failure there matters more than
                // refusing to touch an event whose tenant registration was removed.
                retryTenant = null;
            }
        }

        using var tenant = retryScope.ServiceProvider.GetService<ICurrentTenant>()?.Change(retryTenant);
        var orm = retryScope.ServiceProvider.GetRequiredService<QuickSqlOrm>();
        var retries = row.RetryCount + 1;
        var discarded = retries > options.Value.InboxMaxRetryCount;
        var backoff = discarded
            ? TimeSpan.Zero
            : MotteEventOutboxRunner.Backoff(options.Value.InboxRetryBaseDelay, retries);
        if (!discarded)
        {
            backoff = backoff > options.Value.InboxMaxRetryDelay ? options.Value.InboxMaxRetryDelay : backoff;
        }

        await orm.Update<MotteEventInboxRecord>()
            .Set(record => record.RetryCount, retries)
            .Set(record => record.Status, discarded ? MotteEventInboxRecord.Discarded : MotteEventInboxRecord.Pending)
            .Set(record => record.NextAttemptAt, discarded ? row.NextAttemptAt : now + backoff)
            .Set(record => record.CompletedAtUtc, discarded ? now : row.CompletedAtUtc)
            .Where(record => record.MessageId == row.MessageId && record.Status == MotteEventInboxRecord.Pending)
            .ExecuteAffrowsAsync(cancellationToken)
            .ConfigureAwait(false);

        if (discarded)
        {
            logger?.LogError(
                exception,
                "Inbox event {EventName} ({MessageId}) was discarded after {Retries} retry attempt(s).",
                row.EventName,
                row.MessageId,
                retries);
        }
        else
        {
            logger?.LogWarning(
                exception,
                "Inbox event {EventName} ({MessageId}) failed (retry {Retries}); next try at {NextAttemptAt:o}.",
                row.EventName,
                row.MessageId,
                retries,
                now + backoff);
        }

        return discarded;
    }

    static MotteEventEnvelope ToEnvelope(MotteEventInboxRecord row, long? fallbackTenantId) => new()
    {
        MessageId = row.MessageId,
        EventName = row.EventName,
        EventVersion = row.EventVersion,
        Payload = row.Payload,
        TenantId = row.TenantId ?? fallbackTenantId,
        CorrelationId = row.CorrelationId,
        CausationId = row.CausationId,
        OccurredAtUtc = row.OccurredAtUtc,
    };
}
