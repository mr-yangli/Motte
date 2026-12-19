using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Motte.QuickSql;

namespace Motte.EventBus.QuickSql;

/// <summary>Deletes completed inbox rows and abandoned outbox rows once their retention has passed.</summary>
public sealed class MotteEventBoxRetentionParticipant(IOptions<MotteRetentionOptions> retention) : IMotteRetentionParticipant
{
    /// <inheritdoc />
    public string Name => "event-boxes";

    /// <inheritdoc />
    public async ValueTask<int> PurgeAsync(
        IMotteCrossTenantSession session,
        DateTime utcNow,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var orm = session.Orm;
        var deleted = 0;

        if (retention.Value.EventInboxRetention is { } inboxKeep)
        {
            var cutoff = utcNow - inboxKeep;
            var ids = await orm.Select<MotteEventInboxRecord>()
                .Where(record => record.Status != MotteEventInboxRecord.Pending && record.CompletedAtUtc < cutoff)
                .OrderBy(record => record.CompletedAtUtc)
                .Take(batchSize)
                .Select(record => record.MessageId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (ids.Count > 0)
            {
                deleted += await orm.Delete<MotteEventInboxRecord>()
                    .Where(record => ids.Contains(record.MessageId)
                        && record.Status != MotteEventInboxRecord.Pending
                        && record.CompletedAtUtc < cutoff)
                    .ExecuteAffrowsAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (deleted < batchSize && retention.Value.EventOutboxRetention is { } outboxKeep)
        {
            var cutoff = utcNow - outboxKeep;
            var remaining = batchSize - deleted;
            var ids = await orm.Select<MotteEventOutboxRecord>()
                .Where(record => record.Status == MotteEventOutboxRecord.Abandoned && record.CreatedAtUtc < cutoff)
                .OrderBy(record => record.CreatedAtUtc)
                .Take(remaining)
                .Select(record => record.MessageId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (ids.Count > 0)
            {
                deleted += await orm.Delete<MotteEventOutboxRecord>()
                    .Where(record => ids.Contains(record.MessageId)
                        && record.Status == MotteEventOutboxRecord.Abandoned
                        && record.CreatedAtUtc < cutoff)
                    .ExecuteAffrowsAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return deleted;
    }
}
