namespace Motte.DistributedLocking;

/// <summary>
/// Provider-neutral distributed lock used to keep one critical section to a single instance.
/// </summary>
/// <remarks>
/// <para>
/// The lock is a coordination aid, not a transactional guarantee. A provider backed by Redis guarantees
/// mutual exclusion only while the primary's data is intact: a failover can lose a lock that was not yet
/// replicated, so writes that must never be duplicated still need a database constraint or an idempotency
/// key of their own.
/// </para>
/// <para>
/// Names are global keys and the lock is not reentrant. A caller that needs per-tenant scoping puts the
/// tenant in the name itself; acquiring the same name twice from the same process fails the second time.
/// </para>
/// </remarks>
public interface IMotteDistributedLock
{
    /// <summary>
    /// Tries to acquire the lock named <paramref name="name"/>, waiting at most <paramref name="timeout"/>.
    /// Returns <see langword="null"/> when the lock could not be acquired.
    /// </summary>
    /// <param name="name">The lock name; must not be blank.</param>
    /// <param name="timeout">
    /// How long to wait for the lock. <see cref="TimeSpan.Zero"/> (the default) makes a single attempt;
    /// <see cref="Timeout.InfiniteTimeSpan"/> waits until <paramref name="cancellationToken"/> is cancelled.
    /// </param>
    /// <param name="cancellationToken">Cancels the wait; a cancellation does not acquire a lock.</param>
    /// <returns>The handle to dispose in order to release the lock, or <see langword="null"/>.</returns>
    ValueTask<IMotteDistributedLockHandle?> TryAcquireAsync(
        string name,
        TimeSpan timeout = default,
        CancellationToken cancellationToken = default);
}
