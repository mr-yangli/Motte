using Microsoft.Extensions.DependencyInjection;
using QuickSql;

namespace Motte.EventBus.QuickSql;

/// <summary>Persists envelopes to the outbox, joining the ambient QuickSql transaction when one is active.</summary>
/// <remarks>
/// The scoped ORM is resolved when the envelope is written rather than when this store is constructed, so
/// connection routing sees the tenant applied by the caller (notably an inbound message wrapped in its
/// envelope's tenant scope).
/// </remarks>
public sealed class MotteEventOutbox(IServiceProvider services, TimeProvider timeProvider) : IMotteIntegrationEventOutbox
{
    /// <inheritdoc />
    public async ValueTask EnqueueAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var orm = services.GetRequiredService<QuickSqlOrm>();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await orm.Insert(new MotteEventOutboxRecord
        {
            MessageId = envelope.MessageId,
            EventName = envelope.EventName,
            EventVersion = envelope.EventVersion,
            Payload = envelope.Payload,
            TenantId = envelope.TenantId,
            CorrelationId = envelope.CorrelationId,
            CausationId = envelope.CausationId,
            OccurredAtUtc = envelope.OccurredAtUtc,
            CreatedAtUtc = now,
            Attempts = 0,
            NextAttemptAt = now,
        }).ExecuteAffrowsAsync(cancellationToken).ConfigureAwait(false);
    }
}
