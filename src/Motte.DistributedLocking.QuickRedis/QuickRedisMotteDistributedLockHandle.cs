using QuickRedis;

namespace Motte.DistributedLocking.QuickRedis;

/// <summary>Releases a QuickRedis lock on dispose; a lost or already released lock frees nothing.</summary>
sealed class QuickRedisMotteDistributedLockHandle : IMotteDistributedLockHandle
{
    readonly QuickRedisLock _lock;
    readonly CancellationToken _lostToken;

    internal QuickRedisMotteDistributedLockHandle(string name, QuickRedisLock redisLock)
    {
        Name = name;
        _lock = redisLock;
        // Captured now: QuickRedis disposes its source on release, and reading the token property from a
        // disposed source throws.
        _lostToken = redisLock.HandleLostToken;
    }

    public string Name { get; }

    public bool IsLost => _lock.IsLost;

    public CancellationToken HandleLostToken => _lostToken;

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _lock.DisposeAsync();
        }
        catch (Exception)
        {
            // Release is best effort: the lease expires on its own, and throwing from a using block would
            // mask the exception the caller was already unwinding.
        }
    }
}
