using Motte.Caching;
using Motte.Health;
using Motte.Results;

namespace Motte.Caching.QuickRedis;

/// <summary>
/// Proves the Redis endpoint answers, for hosts that installed this provider and therefore depend on it.
/// </summary>
/// <remarks>
/// An existence read on a key nobody writes: it costs one round trip, touches no data, and a provider whose
/// connection is dead fails it the same way a real command would.
/// </remarks>
public sealed class MotteRedisProbe(IMotteCache cache) : IMotteDependencyProbe
{
    /// <inheritdoc />
    public string Name => "cache";

    /// <inheritdoc />
    public async ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            await cache.KeyExistsAsync("motte:health:probe", cancellationToken).ConfigureAwait(false);
            return MotteResult.Success();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Connection strings and endpoint names stay out of the response; the host's log is the place.
            return MotteResult.Failure(new MotteError("Health.CacheUnavailable", "The cache did not answer."));
        }
    }
}
