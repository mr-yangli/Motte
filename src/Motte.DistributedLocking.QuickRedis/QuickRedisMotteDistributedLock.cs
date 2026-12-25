using Microsoft.Extensions.Options;
using QuickRedis;

namespace Motte.DistributedLocking.QuickRedis;

/// <summary>QuickRedis implementation of the distributed lock, backed by its atomic SET NX PX primitive.</summary>
/// <remarks>
/// <para>
/// Acquisition is one <c>SET key token PX lease NX</c>, release is a Lua compare-and-delete on the owner
/// token, and renewal is a Lua compare-and-pexpire. A holder that dies stops renewing and the key expires,
/// so the next attempt succeeds after the lease; a late release from that holder matches nothing and
/// cannot delete the lock its successor now owns.
/// </para>
/// <para>
/// Mutual exclusion depends on the Redis primary keeping the key: an asynchronous failover can lose an
/// unreplicated lock and allow two holders briefly. The lock is a coordination aid, not a transactional
/// guarantee — writes that must not be duplicated still need a database constraint or idempotency key.
/// </para>
/// </remarks>
public sealed class QuickRedisMotteDistributedLock : IMotteDistributedLock, IMotteRedisDistributedLockingHealth
{
    readonly IRedisClient _redis;
    readonly string _prefix;
    readonly TimeSpan _leaseDuration;
    readonly TimeSpan? _renewInterval;

    /// <summary>Creates a lock over one client, validating options up front.</summary>
    /// <param name="redis">The Redis client shared by this provider.</param>
    /// <param name="options">Provider options holding the key prefix, lease and renewal interval.</param>
    public QuickRedisMotteDistributedLock(IRedisClient redis, IOptions<MotteRedisDistributedLockingOptions> options)
    {
        ArgumentNullException.ThrowIfNull(redis);
        ArgumentNullException.ThrowIfNull(options);
        options.Value.Validate();

        _redis = redis;
        _prefix = options.Value.ResolveKeyPrefix();
        _leaseDuration = options.Value.LeaseDuration;
        _renewInterval = options.Value.RenewInterval;
    }

    /// <inheritdoc />
    public async ValueTask<IMotteDistributedLockHandle?> TryAcquireAsync(
        string name,
        TimeSpan timeout = default,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (timeout != Timeout.InfiniteTimeSpan && timeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                timeout,
                "The lock wait timeout cannot be negative, except Timeout.InfiniteTimeSpan.");
        }

        // QuickRedis treats null as an unbounded wait while negative values are rejected, which is the
        // same meaning Timeout.InfiniteTimeSpan carries at this contract.
        var wait = timeout == Timeout.InfiniteTimeSpan ? null : (TimeSpan?)timeout;
        var acquired = await _redis.AcquireAsync(
            _prefix + name,
            _leaseDuration,
            wait,
            _renewInterval,
            cancellationToken);
        return acquired is null ? null : new QuickRedisMotteDistributedLockHandle(name, acquired);
    }

    /// <inheritdoc />
    public ValueTask<bool> PingAsync(CancellationToken cancellationToken) => _redis.PingAsync(cancellationToken);
}
