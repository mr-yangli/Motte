using System.Reflection;
using System.Text;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Motte.EventBus.RabbitMq;

/// <summary>Publishes integration event envelopes to RabbitMQ with publisher confirms.</summary>
/// <remarks>
/// A publish completes only after the broker confirmed it, so the outbox can delete the row safely. The
/// connection and confirm channel are recreated lazily after a failure; a failed publish rethrows so the
/// caller (normally the outbox dispatcher) records the attempt instead of treating the event as sent.
/// </remarks>
public sealed class RabbitMqIntegrationEventTransport(IOptions<MotteRabbitMqOptions> options) : IMotteEventTransport, IAsyncDisposable
{
    readonly MotteRabbitMqOptions _options = options.Value;
    readonly SemaphoreSlim _lock = new(1, 1);
    IConnection? _connection;
    IChannel? _channel;
    bool _disposed;

    /// <inheritdoc />
    public async ValueTask PublishAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await EnsureChannelAsync(cancellationToken).ConfigureAwait(false);
            var properties = new BasicProperties
            {
                DeliveryMode = DeliveryModes.Persistent,
                MessageId = envelope.MessageId,
                CorrelationId = envelope.CorrelationId,
                Type = envelope.EventName,
                ContentType = "application/json",
                AppId = "Motte",
                Timestamp = new AmqpTimestamp(new DateTimeOffset(DateTime.SpecifyKind(envelope.OccurredAtUtc, DateTimeKind.Utc)).ToUnixTimeSeconds()),
            };
            var body = Encoding.UTF8.GetBytes(MotteEventJson.SerializeEnvelope(envelope));
            try
            {
                await _channel!.BasicPublishAsync(
                    exchange: _options.ExchangeName,
                    routingKey: envelope.EventName,
                    mandatory: false,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await ResetAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask PublishManyAsync(
        IReadOnlyList<MotteEventEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await EnsureChannelAsync(cancellationToken).ConfigureAwait(false);
            foreach (var envelope in envelopes)
            {
                var properties = new BasicProperties
                {
                    DeliveryMode = DeliveryModes.Persistent,
                    MessageId = envelope.MessageId,
                    CorrelationId = envelope.CorrelationId,
                    Type = envelope.EventName,
                    ContentType = "application/json",
                    AppId = "Motte",
                    Timestamp = new AmqpTimestamp(new DateTimeOffset(DateTime.SpecifyKind(envelope.OccurredAtUtc, DateTimeKind.Utc)).ToUnixTimeSeconds()),
                };
                var body = Encoding.UTF8.GetBytes(MotteEventJson.SerializeEnvelope(envelope));
                try
                {
                    await _channel!.BasicPublishAsync(
                        exchange: _options.ExchangeName,
                        routingKey: envelope.EventName,
                        mandatory: false,
                        basicProperties: properties,
                        body: body,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    await ResetAsync().ConfigureAwait(false);
                    throw;
                }
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    async Task EnsureChannelAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
        {
            return;
        }

        await ResetAsync().ConfigureAwait(false);
        var factory = new ConnectionFactory { Uri = new Uri(_options.ConnectionString!) };
        _connection = await factory.CreateConnectionAsync("motte-eventbus-publisher", cancellationToken).ConfigureAwait(false);
        _channel = await _connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken).ConfigureAwait(false);
        await _channel.ExchangeDeclareAsync(
            exchange: _options.ExchangeName,
            type: _options.ExchangeType,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    async Task ResetAsync()
    {
        if (_channel is not null)
        {
            try
            {
                await _channel.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }

            _channel = null;
        }

        if (_connection is not null)
        {
            try
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
            }

            _connection = null;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            await ResetAsync().ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }
}
