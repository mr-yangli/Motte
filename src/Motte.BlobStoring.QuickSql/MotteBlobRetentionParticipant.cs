using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuickSql;
using Motte.QuickSql;

namespace Motte.BlobStoring.QuickSql;

/// <summary>
/// Deletes stored objects and their rows once they pass <see cref="MotteRetentionOptions.BlobRetention"/>.
/// </summary>
/// <remarks>
/// <para>
/// Off by default: unlike an idempotency record or an expired token, the object <i>is</i> the user's data, so
/// nothing is removed until an operator says how long it lives.
/// </para>
/// <para>
/// Bytes first, row second. A row that outlives its bytes shows up as a broken download, while bytes without a
/// row are invisible to everyone — the ordering decides which of the two a crash leaves behind, and a broken
/// link is the one an operator can act on. Rows whose recorded provider is no longer configured are still
/// removed, because keeping them would make every pass retry an object it cannot reach; the count is logged.
/// </para>
/// </remarks>
public sealed class MotteBlobRetentionParticipant(
    IOptions<MotteRetentionOptions> retention,
    IEnumerable<IMotteBlobProvider> providers,
    ILogger<MotteBlobRetentionParticipant> logger) : IMotteRetentionParticipant
{
    /// <inheritdoc />
    public string Name => "stored-objects";

    /// <inheritdoc />
    public async ValueTask<int> PurgeAsync(
        IMotteCrossTenantSession session,
        DateTime utcNow,
        int batchSize,
        CancellationToken cancellationToken)
    {
        if (retention.Value.BlobRetention is not { } keep)
        {
            return 0;
        }

        var cutoff = utcNow - keep;
        var orm = session.Orm;
        var rows = await orm.Select<MotteBlobRecord>()
            .Where(record => record.CreationTime < cutoff)
            .OrderBy(record => record.CreationTime)
            .Take(batchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return 0;
        }

        var unreachable = 0;
        foreach (var row in rows)
        {
            IMotteBlobProvider? provider = null;
            foreach (var candidate in providers)
            {
                if (string.Equals(candidate.Name, row.Provider, StringComparison.Ordinal))
                {
                    provider = candidate;
                    break;
                }
            }

            if (provider is null)
            {
                unreachable++;
                continue;
            }

            // A provider that refuses the delete still loses its row: the row is what the policy governs, and
            // keeping it would make every later pass retry the same object forever.
            await provider.DeleteAsync(row.Container, row.Key, cancellationToken).ConfigureAwait(false);
        }

        if (unreachable > 0)
        {
            logger.LogWarning(
                "{Count} expired object(s) named a provider this host no longer configures, so their bytes "
                + "stay in the bucket. Rows are removed anyway; sweeping the bucket by prefix is the way back.",
                unreachable);
        }

        var ids = rows.Select(static row => row.Id).ToArray();

        // The cutoff is repeated: a row selected into this batch may have been rewritten since, and removing
        // that one would delete an object that is no longer expired.
        return await orm.Delete<MotteBlobRecord>()
            .Where(record => ids.Contains(record.Id) && record.CreationTime < cutoff)
            .ExecuteAffrowsAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
