namespace Motte.EventBus;

/// <summary>The wire and storage shape of one integration event.</summary>
/// <remarks>
/// The envelope is stable across transports and the outbox/inbox tables. <see cref="Payload"/> is JSON for
/// <see cref="EventName"/>; the message carries no access token or unnecessary personal data.
/// </remarks>
public sealed record MotteEventEnvelope
{
    /// <summary>Stable identifier of this event occurrence, used for de-duplication.</summary>
    public required string MessageId { get; init; }

    /// <summary>Stable event name, which is the full CLR type name of the event.</summary>
    public required string EventName { get; init; }

    /// <summary>Payload schema version.</summary>
    public int EventVersion { get; init; } = 1;

    /// <summary>JSON payload of the event.</summary>
    public required string Payload { get; init; }

    /// <summary>Tenant the event was raised under, or <see langword="null"/> for the host.</summary>
    public long? TenantId { get; init; }

    /// <summary>Correlation identifier of the operation that raised the event.</summary>
    public string? CorrelationId { get; init; }

    /// <summary>Identifier of the event or operation that caused this one, when known.</summary>
    public string? CausationId { get; init; }

    /// <summary>UTC instant the event occurred.</summary>
    public DateTime OccurredAtUtc { get; init; }
}
