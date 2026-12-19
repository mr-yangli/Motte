using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Motte.EventBus.QuickSql;

/// <summary>Runs <see cref="MotteEventInboxRunner"/> on the configured poll interval.</summary>
public sealed class MotteEventInboxService(
    MotteEventInboxRunner runner,
    IOptions<MotteEventBusOptions> options,
    TimeProvider timeProvider,
    ILogger<MotteEventInboxService>? logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(options.Value.PollInterval, timeProvider);
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await runner.RunOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    logger?.LogError(exception, "The inbox processing pass failed. The next interval tries again.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
