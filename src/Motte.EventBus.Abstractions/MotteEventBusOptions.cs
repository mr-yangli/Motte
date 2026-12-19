namespace Motte.EventBus;

/// <summary>Options for the integration event bus, the local queue, and the outbox/inbox dispatchers.</summary>
/// <remarks>Bound from <c>Motte:EventBus</c> by the event bus module.</remarks>
public sealed class MotteEventBusOptions
{
    /// <summary>Configuration section this type is bound from.</summary>
    public const string SectionName = "Motte:EventBus";

    /// <summary>Gets or sets whether a publish inside a unit of work goes through the outbox when one is registered.</summary>
    public bool UseOutbox { get; set; } = true;

    /// <summary>Gets or sets the capacity of the bounded local queue.</summary>
    public int LocalQueueCapacity { get; set; } = 1000;

    /// <summary>Gets or sets what a publish does when the local queue is full.</summary>
    public MotteLocalQueueFullMode LocalQueueFullMode { get; set; } = MotteLocalQueueFullMode.Reject;

    /// <summary>Gets or sets the number of local delivery workers.</summary>
    public int LocalWorkerCount { get; set; } = 1;

    /// <summary>Gets or sets how many times a local delivery is attempted before it is recorded as dead-lettered.</summary>
    public int LocalMaxDeliveryAttempts { get; set; } = 5;

    /// <summary>Gets or sets the delay between local delivery attempts.</summary>
    public TimeSpan LocalRetryDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Gets or sets how long shutdown waits for queued local events to drain.</summary>
    public TimeSpan ShutdownDrainTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets how often the outbox and inbox dispatchers run.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets or sets how many rows one outbox batch claims.</summary>
    public int OutboxBatchSize { get; set; } = 100;

    /// <summary>Gets or sets how many publish attempts an outbox row gets before it is abandoned.</summary>
    public int OutboxMaxAttempts { get; set; } = 10;

    /// <summary>Gets or sets the base delay after a failed outbox publish; it doubles per attempt.</summary>
    public TimeSpan OutboxRetryDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets the lease duration held by one outbox dispatcher pass.</summary>
    public TimeSpan DispatcherLeaseDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets or sets whether incoming events are stored in the inbox before handlers run.</summary>
    public bool InboxEnabled { get; set; } = true;

    /// <summary>Gets or sets how many inbox rows one processing batch claims.</summary>
    public int InboxBatchSize { get; set; } = 100;

    /// <summary>Gets or sets how many times an inbox event is retried before it is discarded.</summary>
    public int InboxMaxRetryCount { get; set; } = 10;

    /// <summary>Gets or sets the base delay after a failed inbox event; it doubles per retry.</summary>
    public TimeSpan InboxRetryBaseDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets the upper bound of the exponential inbox retry delay.</summary>
    public TimeSpan InboxMaxRetryDelay { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Throws when a value cannot be applied.</summary>
    public void Validate()
    {
        if (!Enum.IsDefined(LocalQueueFullMode))
        {
            throw new ArgumentOutOfRangeException(nameof(LocalQueueFullMode), LocalQueueFullMode, "The local queue full mode must be Reject or Wait.");
        }

        if (LocalQueueCapacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(LocalQueueCapacity), LocalQueueCapacity, "The local queue capacity must be positive.");
        }

        if (LocalWorkerCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(LocalWorkerCount), LocalWorkerCount, "The local worker count must be positive.");
        }

        if (LocalMaxDeliveryAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(LocalMaxDeliveryAttempts), LocalMaxDeliveryAttempts, "Local delivery must be attempted at least once.");
        }

        if (LocalRetryDelay < TimeSpan.Zero || OutboxRetryDelay < TimeSpan.Zero || InboxRetryBaseDelay < TimeSpan.Zero || InboxMaxRetryDelay < TimeSpan.Zero)
        {
            throw new ArgumentException("Retry delays cannot be negative.");
        }

        if (ShutdownDrainTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ShutdownDrainTimeout), ShutdownDrainTimeout, "The shutdown drain timeout must be positive.");
        }

        if (PollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(PollInterval), PollInterval, "The poll interval must be positive.");
        }

        if (DispatcherLeaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(DispatcherLeaseDuration), DispatcherLeaseDuration, "The dispatcher lease duration must be positive.");
        }

        if (OutboxBatchSize is < 1 or > 1000 || InboxBatchSize is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(OutboxBatchSize), OutboxBatchSize, "A dispatcher batch holds 1 to 1000 rows.");
        }

        if (OutboxMaxAttempts < 1 || InboxMaxRetryCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(OutboxMaxAttempts), OutboxMaxAttempts, "Outbox attempts must be positive and inbox retries non-negative.");
        }
    }
}
