namespace Motte.DistributedLocking.QuickRedis;

/// <summary>Lets the readiness probe check the Redis endpoint the lock provider is bound to.</summary>
public interface IMotteRedisDistributedLockingHealth
{
    /// <summary>Pings the backing Redis endpoint, answering false when it does not answer.</summary>
    ValueTask<bool> PingAsync(CancellationToken cancellationToken);
}
