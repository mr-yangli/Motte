using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Motte.EventBus;

/// <summary>Drains the bounded local queue with bounded retries and a bounded shutdown drain.</summary>
public sealed class LocalIntegrationEventHostedService(
    LocalIntegrationEventTransport localTransport,
    IServiceProvider services,
    IServiceScopeFactory scopeFactory,
    IOptions<MotteEventBusOptions> options,
    MotteLocalDeadLetterQueue deadLetters,
    ILogger<LocalIntegrationEventHostedService>? logger) : BackgroundService
{
    readonly CancellationTokenSource _abort = new();

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The RabbitMQ provider replaces IMotteEventTransport; when that happened this local drainer must
        // stay idle rather than competing for messages the local channel never sees.
        if (!ReferenceEquals(services.GetService<IMotteEventTransport>(), localTransport))
        {
            return;
        }

        var workers = new Task[options.Value.LocalWorkerCount];
        for (var index = 0; index < workers.Length; index++)
        {
            workers[index] = ConsumeAsync(_abort.Token);
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        localTransport.CompleteWriter();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.ShutdownDrainTimeout);
        try
        {
            if (ExecuteTask is { } execution)
            {
                await execution.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            _abort.Cancel();
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    async Task ConsumeAsync(CancellationToken abortToken)
    {
        try
        {
            await foreach (var envelope in localTransport.Reader.ReadAllAsync(abortToken).ConfigureAwait(false))
            {
                await DeliverAsync(envelope, abortToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (abortToken.IsCancellationRequested)
        {
        }
    }

    async Task DeliverAsync(MotteEventEnvelope envelope, CancellationToken abortToken)
    {
        var settings = options.Value;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var receiver = scope.ServiceProvider.GetRequiredService<IMotteEventReceiver>();
                await receiver.ReceiveAsync(envelope, abortToken).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (abortToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                if (attempt >= settings.LocalMaxDeliveryAttempts)
                {
                    deadLetters.Record(envelope, exception, attempt);
                    logger?.LogError(
                        exception,
                        "Local delivery of integration event {EventName} ({MessageId}) failed after {Attempts} attempt(s).",
                        envelope.EventName,
                        envelope.MessageId,
                        attempt);
                    return;
                }

                logger?.LogWarning(
                    exception,
                    "Local delivery of integration event {EventName} ({MessageId}) failed (attempt {Attempt}/{Max}); retrying.",
                    envelope.EventName,
                    envelope.MessageId,
                    attempt,
                    settings.LocalMaxDeliveryAttempts);
                await Task.Delay(settings.LocalRetryDelay, abortToken).ConfigureAwait(false);
            }
        }
    }
}
