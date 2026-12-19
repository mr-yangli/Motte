using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Motte.Diagnostics;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Motte.EventBus.RabbitMq;

/// <summary>
/// Consumes envelopes from the client's durable queue, acknowledges only after the receiver completes, and
/// moves failed deliveries through the bounded retry queue to the dead-letter queue.
/// </summary>
public sealed class RabbitMqIntegrationEventConsumerService(
    IServiceScopeFactory scopeFactory,
    IOptions<MotteRabbitMqOptions> options,
    ILogger<RabbitMqIntegrationEventConsumerService>? logger) : BackgroundService
{
    const string RetryCountHeader = "x-retry-count";
    const string OriginalRoutingKeyHeader = "x-original-routing-key";

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        while (!stoppingToken.IsCancellationRequested)
        {
            IConnection? connection = null;
            IChannel? channel = null;
            try
            {
                var factory = new ConnectionFactory { Uri = new Uri(settings.ConnectionString!) };
                connection = await factory.CreateConnectionAsync("motte-eventbus-consumer", stoppingToken).ConfigureAwait(false);
                channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken).ConfigureAwait(false);
                await DeclareTopologyAsync(channel, settings, stoppingToken).ConfigureAwait(false);
                await channel.BasicQosAsync(0, (ushort)settings.PrefetchCount, false, stoppingToken).ConfigureAwait(false);

                var consumer = new AsyncEventingBasicConsumer(channel);
                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    try
                    {
                        await HandleMessageAsync(connection, channel, delivery, stoppingToken).ConfigureAwait(false);
                    }
                    catch (Exception exception)
                    {
                        logger?.LogError(exception, "RabbitMQ event handling failed unexpectedly.");
                    }
                };
                channel.ChannelShutdownAsync += (_, _) =>
                {
                    closed.TrySetResult();
                    return Task.CompletedTask;
                };
                connection.ConnectionShutdownAsync += (_, _) =>
                {
                    closed.TrySetResult();
                    return Task.CompletedTask;
                };

                await channel.BasicConsumeAsync(
                    queue: settings.ClientName,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken).ConfigureAwait(false);

                await closed.Task.WaitAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger?.LogWarning(exception, "RabbitMQ consumer connection failed; retrying in {Delay}.", settings.ReconnectDelay);
            }
            finally
            {
                if (channel is not null)
                {
                    try
                    {
                        await channel.DisposeAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }

                if (connection is not null)
                {
                    try
                    {
                        await connection.DisposeAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }

            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await Task.Delay(settings.ReconnectDelay, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    static async Task DeclareTopologyAsync(IChannel channel, MotteRabbitMqOptions settings, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(
            exchange: settings.ExchangeName,
            type: settings.ExchangeType,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        await channel.QueueDeclareAsync(
            queue: settings.ClientName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (settings.RetryEnabled)
        {
            await channel.QueueDeclareAsync(
                queue: settings.RetryQueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-dead-letter-exchange"] = string.Empty,
                    ["x-dead-letter-routing-key"] = settings.ClientName,
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            await channel.QueueDeclareAsync(
                queue: settings.DeadLetterQueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await channel.QueueBindAsync(
            queue: settings.ClientName,
            exchange: settings.ExchangeName,
            routingKey: settings.BindingKey,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    async Task HandleMessageAsync(
        IConnection connection,
        IChannel channel,
        BasicDeliverEventArgs delivery,
        CancellationToken stoppingToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            var json = Encoding.UTF8.GetString(delivery.Body.Span);
            var envelope = MotteEventJson.DeserializeEnvelope(json);
            await using var scope = scopeFactory.CreateAsyncScope();
            var receiver = scope.ServiceProvider.GetRequiredService<IMotteEventReceiver>();
            await receiver.ReceiveAsync(envelope, stoppingToken).ConfigureAwait(false);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown: leave the delivery unacknowledged so the broker redelivers it.
        }
        catch (Exception exception)
        {
            await HandleFailureAsync(connection, channel, delivery, exception).ConfigureAwait(false);
        }
        finally
        {
            MotteDiagnostics.IntegrationEventDuration.Record(
                Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("stage", "broker_consume"));
        }
    }

    async Task HandleFailureAsync(
        IConnection connection,
        IChannel channel,
        BasicDeliverEventArgs delivery,
        Exception exception)
    {
        var settings = options.Value;
        if (!settings.RetryEnabled)
        {
            await TryNackAsync(channel, delivery.DeliveryTag).ConfigureAwait(false);
            MotteDiagnostics.IntegrationBrokerFailures.Add(1, new KeyValuePair<string, object?>("outcome", "requeued"));
            logger?.LogError(exception, "RabbitMQ delivery {MessageId} failed and was requeued.", delivery.BasicProperties?.MessageId);
            return;
        }

        var attempt = TryGetRetryCount(delivery.BasicProperties?.Headers);
        var retryable = attempt < settings.MaxRetryCount;
        var targetQueue = retryable ? settings.RetryQueueName : settings.DeadLetterQueueName;
        var properties = new BasicProperties
        {
            DeliveryMode = DeliveryModes.Persistent,
            MessageId = delivery.BasicProperties?.MessageId,
            CorrelationId = delivery.BasicProperties?.CorrelationId,
            ContentType = delivery.BasicProperties?.ContentType,
            Type = delivery.BasicProperties?.Type,
        };
        var headers = new Dictionary<string, object?>();
        if (delivery.BasicProperties?.Headers is { } originalHeaders)
        {
            foreach (var pair in originalHeaders)
            {
                headers[pair.Key] = pair.Value;
            }
        }

        headers[RetryCountHeader] = attempt + 1;
        if (!headers.ContainsKey(OriginalRoutingKeyHeader))
        {
            headers[OriginalRoutingKeyHeader] = delivery.RoutingKey;
        }
        if (retryable)
        {
            properties.Expiration = settings.GetRetryIntervalMilliseconds(attempt).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            headers["x-exception-type"] = exception.GetType().FullName;
            var message = exception.Message;
            headers["x-exception-message"] = message.Length > 200 ? message[..200] : message;
        }

        properties.Headers = headers;
        try
        {
            await using var retryChannel = await connection.CreateChannelAsync(cancellationToken: CancellationToken.None).ConfigureAwait(false);
            await retryChannel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: targetQueue,
                mandatory: false,
                basicProperties: properties,
                body: delivery.Body,
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken: CancellationToken.None).ConfigureAwait(false);
            MotteDiagnostics.IntegrationBrokerFailures.Add(
                1, new KeyValuePair<string, object?>("outcome", retryable ? "retry" : "dead_letter"));
            if (retryable)
            {
                logger?.LogWarning(
                    exception,
                    "RabbitMQ delivery {MessageId} failed; retry {Attempt}/{Max} queued for {Delay}ms.",
                    delivery.BasicProperties?.MessageId,
                    attempt + 1,
                    settings.MaxRetryCount,
                    settings.GetRetryIntervalMilliseconds(attempt));
            }
            else
            {
                logger?.LogError(
                    exception,
                    "RabbitMQ delivery {MessageId} failed after {Max} retries and moved to {DeadLetterQueue}.",
                    delivery.BasicProperties?.MessageId,
                    settings.MaxRetryCount,
                    targetQueue);
            }
        }
        catch (Exception retryException)
        {
            logger?.LogWarning(retryException, "Moving the failed delivery to {TargetQueue} failed; requeueing it.", targetQueue);
            await TryNackAsync(channel, delivery.DeliveryTag).ConfigureAwait(false);
        }
    }

    static async Task TryNackAsync(IChannel channel, ulong deliveryTag)
    {
        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true, cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    static int TryGetRetryCount(IDictionary<string, object?>? headers)
    {
        if (headers is null || !headers.TryGetValue(RetryCountHeader, out var value) || value is null)
        {
            return 0;
        }

        return value switch
        {
            int number => Math.Max(0, number),
            long number => number <= 0 ? 0 : number > int.MaxValue ? int.MaxValue : (int)number,
            short number => Math.Max((short)0, number),
            byte number => number,
            string text => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? Math.Max(0, parsed)
                : 0,
            _ => 0,
        };
    }
}
