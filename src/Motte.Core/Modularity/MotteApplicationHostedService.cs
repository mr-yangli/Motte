using Microsoft.Extensions.Hosting;

namespace Motte.Modularity;

/// <summary>Bridges host start/stop to the module lifecycle.</summary>
public sealed class MotteApplicationHostedService(MotteApplication application) : IHostedService
{
    /// <summary>Initializes modules unless the host already initialized them explicitly; a failure here fails startup rather than the first request.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
        => application.IsInitialized
            ? Task.CompletedTask
            : application.InitializeAsync(cancellationToken).AsTask();

    /// <summary>Shuts modules down.</summary>
    public Task StopAsync(CancellationToken cancellationToken)
        => application.ShutdownAsync(cancellationToken).AsTask();
}
