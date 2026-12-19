using Microsoft.Extensions.DependencyInjection;
using QuickSql;

namespace Motte.EventBus.QuickSql;

/// <summary>Stores received envelopes in the inbox, returning false for a duplicate message id.</summary>
/// <remarks>
/// The scoped ORM is resolved when the row is written, after the receiver has applied the envelope's tenant,
/// so a database-per-tenant consumer stores the row in that tenant's database.
/// </remarks>
public sealed class MotteEventInbox(IServiceProvider services, TimeProvider timeProvider) : IMotteIntegrationEventInbox
{
    /// <inheritdoc />
    public async ValueTask<bool> EnqueueAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var orm = services.GetRequiredService<QuickSqlOrm>();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            await orm.Insert(new MotteEventInboxRecord
            {
                MessageId = envelope.MessageId,
                EventName = envelope.EventName,
                EventVersion = envelope.EventVersion,
                Payload = envelope.Payload,
                TenantId = envelope.TenantId,
                CorrelationId = envelope.CorrelationId,
                CausationId = envelope.CausationId,
                OccurredAtUtc = envelope.OccurredAtUtc,
                ReceivedAtUtc = now,
                Status = MotteEventInboxRecord.Pending,
                RetryCount = 0,
                NextAttemptAt = now,
            }).ExecuteAffrowsAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateException)
        {
            // Only a row that already exists for this message id proves a duplicate; any other storage failure
            // must propagate so the transport does not acknowledge a message that was never stored.
            var duplicate = await orm.Select<MotteEventInboxRecord>()
                .Where(record => record.MessageId == envelope.MessageId)
                .CountAsync(cancellationToken)
                .ConfigureAwait(false) > 0;
            if (!duplicate)
            {
                throw;
            }

            Motte.Diagnostics.MotteDiagnostics.IntegrationInbox.Add(1, new KeyValuePair<string, object?>("outcome", "duplicate"));
            return false;
        }
    }
}
