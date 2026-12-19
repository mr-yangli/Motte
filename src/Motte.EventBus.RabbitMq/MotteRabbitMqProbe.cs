using Microsoft.Extensions.Options;
using Motte.Conventions;
using Motte.Health;
using Motte.Results;
using RabbitMQ.Client;

namespace Motte.EventBus.RabbitMq;

/// <summary>Proves the configured broker accepts a connection, for hosts that installed this provider.</summary>
/// <remarks>
/// The probe opens a short-lived connection and closes it without publishing anything; connection strings and
/// broker details stay out of the returned error. Registration is explicit in the module, so a host that never
/// installs <c>Motte.EventBus.RabbitMq</c> is never asked about it.
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteRabbitMqProbe(IOptions<MotteRabbitMqOptions> options) : IMotteDependencyProbe
{
    /// <inheritdoc />
    public string Name => "rabbitmq";

    /// <inheritdoc />
    public async ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            var settings = options.Value;
            var factory = new ConnectionFactory
            {
                Uri = new Uri(settings.ConnectionString!),
                RequestedConnectionTimeout = TimeSpan.FromSeconds(3),
            };
            await using var connection = await factory.CreateConnectionAsync("motte-health-probe", cancellationToken).ConfigureAwait(false);
            return connection.IsOpen
                ? MotteResult.Success()
                : MotteResult.Failure(new MotteError("Health.RabbitMqUnavailable", "The message broker did not answer."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return MotteResult.Failure(new MotteError("Health.RabbitMqUnavailable", "The message broker did not answer."));
        }
    }
}
