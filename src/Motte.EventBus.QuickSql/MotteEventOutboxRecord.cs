using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using QuickSql.Metadata;

namespace Motte.EventBus.QuickSql;

/// <summary>One integration event waiting to be published, written in the transaction that raised it.</summary>
/// <remarks>
/// Rows are deleted once the transport confirms the publish. A failed publish stays with an attempt count and
/// a next-attempt time; exhausting the attempts marks it abandoned for the retention sweep instead of
/// retrying forever.
/// </remarks>
[Table("MotteEventOutbox")]
[Index(nameof(Status), nameof(NextAttemptAt))]
public sealed class MotteEventOutboxRecord
{
    internal const int Pending = 0;
    internal const int Abandoned = 1;

    /// <summary>Stable message identifier; also the primary key.</summary>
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

    /// <summary>UTC instant the row was written.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Publish attempts already made.</summary>
    public int Attempts { get; set; }

    /// <summary>Pending or abandoned.</summary>
    public int Status { get; set; }

    /// <summary>Earliest UTC instant the next publish attempt may run.</summary>
    public DateTime NextAttemptAt { get; set; }
}
