namespace Motte.DistributedLocking;

/// <summary>
/// A held distributed lock, released by disposing it.
/// </summary>
public interface IMotteDistributedLockHandle : IAsyncDisposable
{
    /// <summary>The name the lock was acquired under, before any provider prefix.</summary>
    string Name { get; }

    /// <summary>
    /// Whether the provider has already detected that the lock was lost — renewal failed, or another holder
    /// took it after the lease expired. A provider that renews in the background reports this shortly after
    /// the loss; without renewal it stays <see langword="false"/> and the caller relies on the lease bound.
    /// </summary>
    bool IsLost { get; }

    /// <summary>
    /// Cancelled when the lock is lost, so a caller can abort work that may already have outlived its lease.
    /// Subscribe while the handle is held: a provider may dispose its internal source on release.
    /// </summary>
    CancellationToken HandleLostToken { get; }
}
