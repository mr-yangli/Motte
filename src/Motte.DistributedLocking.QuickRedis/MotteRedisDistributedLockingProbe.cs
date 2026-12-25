using Motte.Conventions;
using Motte.Health;
using Motte.Results;

namespace Motte.DistributedLocking.QuickRedis;

/// <summary>
/// Proves the Redis endpoint answers, for hosts that installed this provider and therefore depend on it.
/// </summary>
/// <remarks>
/// Registration is <see cref="MotteRegisterServicesAttribute.Ignore"/> on purpose. The convention scan would
/// otherwise bind this probe into every host that merely references the package, and a host that references it
/// without configuring a lock provider has nothing meaningful to check. <c>AddMotteRedisDistributedLocking</c>
/// registers it at the moment the dependency actually exists.
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteRedisDistributedLockingProbe(IMotteDistributedLock distributedLock) : IMotteDependencyProbe
{
    /// <inheritdoc />
    public string Name => "distributed-lock";

    /// <inheritdoc />
    public async ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
    {
        if (distributedLock is not IMotteRedisDistributedLockingHealth health)
        {
            return MotteResult.Success();
        }

        try
        {
            return await health.PingAsync(cancellationToken)
                ? MotteResult.Success()
                : MotteResult.Failure(new MotteError("Health.DistributedLockingUnavailable", "The distributed lock store did not answer."));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Connection strings and endpoint names stay out of the response; the host's log is the place.
            return MotteResult.Failure(new MotteError("Health.DistributedLockingUnavailable", "The distributed lock store did not answer."));
        }
    }
}
