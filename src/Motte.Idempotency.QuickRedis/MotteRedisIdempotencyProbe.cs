using Motte.Conventions;
using Motte.Health;
using Motte.Results;

namespace Motte.Idempotency.QuickRedis;

/// <summary>
/// Proves the Redis endpoint answers, for hosts that installed this provider and therefore depend on it.
/// </summary>
/// <remarks>
/// Registration is <see cref="MotteRegisterServicesAttribute.Ignore"/> on purpose. The convention scan would
/// otherwise bind this probe into every host that merely references the package, and a host that references it
/// without registering the Redis idempotency store has nothing meaningful to check. <c>AddMotteRedisIdempotency</c>
/// registers it at the moment the dependency actually exists.
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteRedisIdempotencyProbe(IMotteIdempotencyStore store) : IMotteDependencyProbe
{
    /// <inheritdoc />
    public string Name => "idempotency";

    /// <inheritdoc />
    public async ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
    {
        if (store is not IMotteRedisIdempotencyHealth health)
        {
            return MotteResult.Success();
        }

        try
        {
            return await health.PingAsync(cancellationToken)
                ? MotteResult.Success()
                : MotteResult.Failure(new MotteError("Health.IdempotencyUnavailable", "The idempotency store did not answer."));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Connection strings and endpoint names stay out of the response; the host's log is the place.
            return MotteResult.Failure(new MotteError("Health.IdempotencyUnavailable", "The idempotency store did not answer."));
        }
    }
}
