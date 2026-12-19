namespace Motte.EventBus.RabbitMq;

/// <summary>Options for the RabbitMQ integration event transport.</summary>
/// <remarks>Bound from <c>Motte:EventBus:RabbitMq</c>.</remarks>
public sealed class MotteRabbitMqOptions
{
    /// <summary>Configuration section this type is bound from.</summary>
    public const string SectionName = "Motte:EventBus:RabbitMq";

    /// <summary>Gets or sets the AMQP connection string, for example <c>amqp://user:pass@host:5672/</c>.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Gets or sets the durable queue this application consumes from.</summary>
    public string ClientName { get; set; } = string.Empty;

    /// <summary>Gets or sets the durable exchange events are published to.</summary>
    public string ExchangeName { get; set; } = "Motte";

    /// <summary>Gets or sets the exchange type. Topic is the default so a binding key can select events.</summary>
    public string ExchangeType { get; set; } = "topic";

    /// <summary>Gets or sets the routing key pattern bound to <see cref="ClientName"/>.</summary>
    public string BindingKey { get; set; } = "#";

    /// <summary>Gets or sets the consumer prefetch count.</summary>
    public int PrefetchCount { get; set; } = 10;

    /// <summary>Gets or sets how long the consumer waits before reconnecting after a connection failure.</summary>
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets or sets whether failed deliveries go to the retry/dead-letter queues instead of requeueing immediately.</summary>
    public bool RetryEnabled { get; set; } = true;

    /// <summary>Gets or sets how many retry deliveries a failed message gets before it is parked in the dead-letter queue.</summary>
    public int MaxRetryCount { get; set; } = 5;

    /// <summary>Gets or sets the retry delays in milliseconds; each retry level uses the matching entry or the last one.</summary>
    public int[] RetryIntervalMilliseconds { get; set; } = [30_000, 120_000, 600_000, 1_800_000, 7_200_000];

    /// <summary>Gets or sets the suffix of the retry queue.</summary>
    public string RetryQueueSuffix { get; set; } = ".retry";

    /// <summary>Gets or sets the suffix of the dead-letter queue.</summary>
    public string DeadLetterQueueSuffix { get; set; } = ".dead";

    /// <summary>The retry queue name for this client.</summary>
    public string RetryQueueName => ClientName + RetryQueueSuffix;

    /// <summary>The dead-letter queue name for this client.</summary>
    public string DeadLetterQueueName => ClientName + DeadLetterQueueSuffix;

    /// <summary>Returns the delay to use before the given zero-based retry.</summary>
    public int GetRetryIntervalMilliseconds(int retry)
    {
        if (RetryIntervalMilliseconds is not { Length: > 0 })
        {
            return 0;
        }

        return RetryIntervalMilliseconds[Math.Clamp(retry, 0, RetryIntervalMilliseconds.Length - 1)];
    }

    /// <summary>Throws when a value cannot be applied.</summary>
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ConnectionString);
        if (!Uri.TryCreate(ConnectionString, UriKind.Absolute, out var brokerUri)
            || (brokerUri.Scheme != "amqp" && brokerUri.Scheme != "amqps")
            || string.IsNullOrWhiteSpace(brokerUri.Host))
        {
            throw new ArgumentException(
                "The AMQP connection string must be an absolute amqp:// or amqps:// URI with a host.",
                nameof(ConnectionString));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(ClientName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ExchangeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ExchangeType);
        ArgumentException.ThrowIfNullOrWhiteSpace(BindingKey);
        if (RetryEnabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(RetryQueueSuffix);
            ArgumentException.ThrowIfNullOrWhiteSpace(DeadLetterQueueSuffix);
            if (string.Equals(RetryQueueSuffix, DeadLetterQueueSuffix, StringComparison.Ordinal))
            {
                throw new ArgumentException("The retry and dead-letter queue suffixes must differ.");
            }
        }

        if (PrefetchCount is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(PrefetchCount), PrefetchCount, "The prefetch count must be between 1 and 1000.");
        }

        if (ReconnectDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ReconnectDelay), ReconnectDelay, "The reconnect delay must be positive.");
        }

        if (MaxRetryCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxRetryCount), MaxRetryCount, "The retry count cannot be negative.");
        }

        if (RetryIntervalMilliseconds is { Length: > 0 } intervals && Array.Exists(intervals, static value => value < 0))
        {
            throw new ArgumentException("Retry intervals cannot be negative.", nameof(RetryIntervalMilliseconds));
        }
    }
}
