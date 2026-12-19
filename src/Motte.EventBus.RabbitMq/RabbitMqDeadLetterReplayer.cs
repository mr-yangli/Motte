using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Motte.EventBus.RabbitMq;

/// <summary>
/// Replays parked deliveries from the client's dead-letter queue back through the event exchange.
/// </summary>
/// <remarks>
/// Internal retry headers are stripped so the replayed message gets a fresh retry budget; the original
/// routing key is restored from <c>x-original-routing-key</c> (falling back to the envelope's event name).
/// The optional callback runs before republishing — use it to reset a discarded inbox row for the envelope's
/// message id, because the inbox rejects a redelivery whose id is still recorded. A failure stops the pass and
/// leaves that message in the dead-letter queue for the operator.
/// </remarks>
public sealed class RabbitMqDeadLetterReplayer(
    IOptions<MotteRabbitMqOptions> options,
    ILogger<RabbitMqDeadLetterReplayer>? logger)
{
    const string RetryCountHeader = "x-retry-count";
    const string OriginalRoutingKeyHeader = "x-original-routing-key";
    const string ExceptionTypeHeader = "x-exception-type";
    const string ExceptionMessageHeader = "x-exception-message";

    /// <summary>Replays up to <paramref name="maxMessages"/> dead-letter deliveries.</summary>
    /// <param name="maxMessages">Upper bound for one pass; must be positive.</param>
    /// <param name="beforeRepublish">Optional hook invoked with each envelope before it is republished.</param>
    /// <param name="cancellationToken">Cancels the pass.</param>
    public async ValueTask<MotteDeadLetterReplayResult> ReplayAsync(
        int maxMessages = 100,
        Func<MotteEventEnvelope, CancellationToken, ValueTask>? beforeRepublish = null,
        CancellationToken cancellationToken = default)
    {
        if (maxMessages < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxMessages), maxMessages, "A replay pass must allow at least one message.");
        }

        var settings = options.Value;
        var factory = new ConnectionFactory
        {
            Uri = new Uri(settings.ConnectionString!),
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
        };
        await using var connection = await factory.CreateConnectionAsync("motte-eventbus-dlq-replay", cancellationToken).ConfigureAwait(false);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken).ConfigureAwait(false);
        await channel.QueueDeclareAsync(
            queue: settings.DeadLetterQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await channel.ExchangeDeclareAsync(
            exchange: settings.ExchangeName,
            type: settings.ExchangeType,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var replayed = 0;
        var failed = 0;
        for (var index = 0; index < maxMessages; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var delivery = await channel.BasicGetAsync(settings.DeadLetterQueueName, autoAck: false, cancellationToken).ConfigureAwait(false);
            if (delivery is null)
            {
                break;
            }

            try
            {
                var envelope = MotteEventJson.DeserializeEnvelope(Encoding.UTF8.GetString(delivery.Body.Span));
                if (beforeRepublish is not null)
                {
                    await beforeRepublish(envelope, cancellationToken).ConfigureAwait(false);
                }

                var routingKey = HeaderText(delivery.BasicProperties?.Headers, OriginalRoutingKeyHeader);
                if (string.IsNullOrWhiteSpace(routingKey))
                {
                    routingKey = envelope.EventName;
                }

                await channel.BasicPublishAsync(
                    exchange: settings.ExchangeName,
                    routingKey: routingKey,
                    mandatory: false,
                    basicProperties: BuildProperties(delivery.BasicProperties),
                    body: delivery.Body,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken: CancellationToken.None).ConfigureAwait(false);
                replayed++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await TryNackAsync(channel, delivery.DeliveryTag).ConfigureAwait(false);
                throw;
            }
            catch (Exception exception)
            {
                failed++;
                await TryNackAsync(channel, delivery.DeliveryTag).ConfigureAwait(false);
                logger?.LogWarning(
                    exception,
                    "Dead-letter replay of {MessageId} failed; it stays in {DeadLetterQueue}.",
                    delivery.BasicProperties?.MessageId,
                    settings.DeadLetterQueueName);
                break;
            }
        }

        if (replayed > 0)
        {
            logger?.LogInformation(
                "Replayed {Replayed} dead-letter message(s) to {Exchange}.",
                replayed,
                settings.ExchangeName);
        }

        return new MotteDeadLetterReplayResult(replayed, failed);
    }

    static BasicProperties BuildProperties(IReadOnlyBasicProperties? original)
    {
        var properties = new BasicProperties
        {
            DeliveryMode = DeliveryModes.Persistent,
            MessageId = original?.MessageId,
            CorrelationId = original?.CorrelationId,
            ContentType = original?.ContentType,
            Type = original?.Type,
            AppId = original?.AppId ?? "Motte",
            Timestamp = original?.Timestamp ?? default,
        };
        if (original?.Headers is not { Count: > 0 } source)
        {
            return properties;
        }

        Dictionary<string, object?> headers = [];
        foreach (var pair in source)
        {
            if (pair.Key is RetryCountHeader or OriginalRoutingKeyHeader or ExceptionTypeHeader or ExceptionMessageHeader)
            {
                continue;
            }

            headers[pair.Key] = pair.Value;
        }

        if (headers.Count > 0)
        {
            properties.Headers = headers;
        }

        return properties;
    }

    static string? HeaderText(IDictionary<string, object?>? headers, string key)
    {
        if (headers is null || !headers.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            string text => text,
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        };
    }

    static async ValueTask TryNackAsync(IChannel channel, ulong deliveryTag)
    {
        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true, cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
        }
    }
}
