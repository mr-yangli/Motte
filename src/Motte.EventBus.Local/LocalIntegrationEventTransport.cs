using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace Motte.EventBus;

/// <summary>
/// Bounded in-memory transport backed by <see cref="Channel{T}"/>.
/// </summary>
/// <remarks>
/// The queue never grows without bound: a publish either waits for capacity or fails with
/// <see cref="MotteEventQueueFullException"/>, as configured. Messages do not survive a process restart;
/// durable delivery is the outbox plus a persistent broker.
/// </remarks>
public sealed class LocalIntegrationEventTransport : IMotteEventTransport
{
    readonly Channel<MotteEventEnvelope> _channel;
    readonly int _capacity;
    readonly MotteLocalQueueFullMode _fullMode;

    /// <summary>Creates the bounded queue from <see cref="MotteEventBusOptions"/>.</summary>
    public LocalIntegrationEventTransport(IOptions<MotteEventBusOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var settings = options.Value;
        _capacity = settings.LocalQueueCapacity;
        _fullMode = settings.LocalQueueFullMode;
        _channel = Channel.CreateBounded<MotteEventEnvelope>(new BoundedChannelOptions(_capacity)
        {
            // Wait is the only mode where TryWrite reports a full queue instead of silently dropping;
            // the configured policy is applied by PublishAsync choosing TryWrite versus WriteAsync.
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = settings.LocalWorkerCount == 1,
            SingleWriter = false,
        });
    }

    /// <inheritdoc />
    public ValueTask PublishAsync(MotteEventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        cancellationToken.ThrowIfCancellationRequested();

        if (_fullMode == MotteLocalQueueFullMode.Wait)
        {
            return _channel.Writer.WriteAsync(envelope, cancellationToken);
        }

        if (!_channel.Writer.TryWrite(envelope))
        {
            throw new MotteEventQueueFullException(_capacity);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask PublishManyAsync(
        IReadOnlyList<MotteEventEnvelope> envelopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        foreach (var envelope in envelopes)
        {
            await PublishAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
    }

    internal ChannelReader<MotteEventEnvelope> Reader => _channel.Reader;

    internal void CompleteWriter() => _channel.Writer.TryComplete();
}
