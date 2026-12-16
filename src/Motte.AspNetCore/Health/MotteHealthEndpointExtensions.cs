using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Motte.Health;
using System.Text.Json;

namespace Motte.AspNetCore.Health;

/// <summary>
/// Maps the framework's liveness and readiness endpoints, and marks them so they stay out of the audit trail.
/// </summary>
/// <remarks>
/// <para>
/// Liveness answers from the process alone: a dependency that is briefly unreachable makes a pod restart, which
/// is the wrong treatment for a database blip. Readiness runs every contributed <see cref="IMotteDependencyProbe"/>
/// and returns 503 while one of them fails.
/// </para>
/// <para>
/// The body carries an overall status and the failing probe names only. A probe's own error text — driver
/// messages routinely contain host and port — goes to the log, which is where an operator reads it.
/// </para>
/// </remarks>
public static class MotteHealthEndpointExtensions
{
    /// <summary>Path that reports the process is running.</summary>
    public const string LivePath = "/health/live";

    /// <summary>Path that reports whether this instance may take traffic.</summary>
    public const string ReadyPath = "/health/ready";

    /// <summary>Maps <see cref="LivePath"/> and <see cref="ReadyPath"/> on the host.</summary>
    public static IEndpointRouteBuilder MapMotteHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(LivePath, static (HttpContext context) =>
                WriteAsync(context, new MotteHealthReport("Alive", []), StatusCodes.Status200OK))
            .WithMetadata(MotteHealthEndpointMarker.Instance);

        endpoints.MapGet(ReadyPath, async (
                HttpContext context,
                IEnumerable<IMotteDependencyProbe> probes,
                ILoggerFactory loggerFactory) =>
            {
                var logger = loggerFactory.CreateLogger("Motte.Health");
                List<string> failing = [];
                foreach (var probe in probes)
                {
                    try
                    {
                        var outcome = await probe.CheckAsync(context.RequestAborted).ConfigureAwait(false);
                        if (outcome.IsFailure)
                        {
                            failing.Add(probe.Name);
                            logger.LogWarning(
                                "Readiness probe {Probe} reported {Code}: {Message}",
                                probe.Name,
                                outcome.Error.Code,
                                outcome.Error.Message);
                        }
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        failing.Add(probe.Name);
                        logger.LogError(exception, "Readiness probe {Probe} threw.", probe.Name);
                    }
                }

                await WriteAsync(
                    context,
                    new MotteHealthReport(failing.Count == 0 ? "Ready" : "NotReady", [.. failing]),
                    failing.Count == 0 ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable)
                    .ConfigureAwait(false);
            })
            .WithMetadata(MotteHealthEndpointMarker.Instance);

        return endpoints;
    }

    static Task WriteAsync(HttpContext context, MotteHealthReport report, int statusCode)
    {
        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(report, Options, "application/json", context.RequestAborted);
    }

    static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);
}

/// <summary>Endpoint metadata that exempts a route from audit logging, because a probe is not a business operation.</summary>
public sealed class MotteHealthEndpointMarker
{
    /// <summary>The single instance attached to every health endpoint.</summary>
    public static MotteHealthEndpointMarker Instance { get; } = new();
}

/// <summary>What a health endpoint answers: an overall status and the probes that are currently failing.</summary>
/// <param name="Status"><c>Alive</c>, <c>Ready</c> or <c>NotReady</c>.</param>
/// <param name="Failing">Names of the probes that refused, empty when the instance is healthy.</param>
public sealed record MotteHealthReport(string Status, IReadOnlyList<string> Failing);
