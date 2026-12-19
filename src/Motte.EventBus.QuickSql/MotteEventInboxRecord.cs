using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using QuickSql.Metadata;

namespace Motte.EventBus.QuickSql;

/// <summary>One received integration event stored before its handlers run, de-duplicated by message id.</summary>
[Table("MotteEventInbox")]
[Index(nameof(Status), nameof(NextAttemptAt))]
public sealed class MotteEventInboxRecord
{
    internal const int Pending = 0;
    internal const int Processed = 1;
    internal const int Discarded = 2;

    /// <summary>Stable message identifier; the unique key that makes redelivery idempotent.</summary>
    [Key]
    [MaxLength(64)]
    [QuickColumn(IsIdentity = TriState.No, Length = 64)]
    public string MessageId { get; set; } = string.Empty;

    /// <summary>Stable event name.</summary>
    [Required]
    [MaxLength(256)]
    [QuickColumn(Length = 256)]
    public string EventName { get; set; } = string.Empty;

    /// <summary>Payload schema version.</summary>
    public int EventVersion { get; set; }

    /// <summary>JSON payload.</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Tenant the event was raised under, or null for the host.</summary>
    public long? TenantId { get; set; }

    /// <summary>Correlation identifier of the raising operation.</summary>
    [MaxLength(64)]
    [QuickColumn(Length = 64)]
    public string? CorrelationId { get; set; }

    /// <summary>Identifier of the cause, when known.</summary>
    [MaxLength(64)]
    [QuickColumn(Length = 64)]
    public string? CausationId { get; set; }

    /// <summary>UTC instant the event occurred.</summary>
    public DateTime OccurredAtUtc { get; set; }

    /// <summary>UTC instant the row was received.</summary>
    public DateTime ReceivedAtUtc { get; set; }

    /// <summary>Pending, processed, or discarded.</summary>
    public int Status { get; set; }

    /// <summary>Processing failures recorded so far.</summary>
    public int RetryCount { get; set; }

    /// <summary>Earliest UTC instant the next processing attempt may run.</summary>
    public DateTime NextAttemptAt { get; set; }

    /// <summary>UTC instant processing finished, for processed or discarded rows.</summary>
    public DateTime CompletedAtUtc { get; set; }
}
