namespace Motte.DistributedLocking.QuickRedis;

/// <summary>Options for the QuickRedis backed distributed lock.</summary>
/// <remarks>
/// Bound from <c>Motte:DistributedLocking:Redis</c>. A <see cref="ConnectionString"/> there is all a
/// standalone deployment needs; a host with another topology (replica set, sentinel, cluster) builds the
/// client itself and calls <c>AddMotteRedisDistributedLocking</c> with it.
/// </remarks>
public sealed class MotteRedisDistributedLockingOptions
{
    /// <summary>
    /// Connection string of a standalone Redis server. When set,
    /// <see cref="MotteDistributedLockingQuickRedisModule"/> owns the client and its connection pool is
    /// disposed with the host.
    /// </summary>
    /// <remarks>
    /// A credential inside it is a secret: keep it under <c>ConnectionStrings</c> or a protected source and
    /// leave this property for development settings.
    /// </remarks>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// The key prefix that namespaces every lock, so a shared Redis database never lets two applications
    /// block each other.
    /// </summary>
    /// <remarks>
    /// Left unset, the prefix carries the entry assembly's name. A constant default would let two Motte
    /// applications pointing at one Redis database collide on identical lock names.
    /// </remarks>
    public string? KeyPrefix { get; set; }

    /// <summary>
    /// How long a lock survives without renewal. A holder that dies stops renewing, and the lock becomes
    /// acquirable once this window passes. Between 1 second and 24 hours.
    /// </summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How often the watchdog renews a held lock. <see langword="null"/> disables renewal, for a critical
    /// section that is provably shorter than <see cref="LeaseDuration"/>. When set, at least 100 milliseconds
    /// and shorter than <see cref="LeaseDuration"/>.
    /// </summary>
    public TimeSpan? RenewInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>The prefix actually used, derived from the application name when unset.</summary>
    public string ResolveKeyPrefix()
        => !string.IsNullOrWhiteSpace(KeyPrefix)
            ? KeyPrefix
            : "motte:" + (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "app") + ":lock:";

    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ResolveKeyPrefix());
        if (LeaseDuration < TimeSpan.FromSeconds(1) || LeaseDuration > TimeSpan.FromHours(24))
        {
            throw new ArgumentOutOfRangeException(
                nameof(LeaseDuration),
                LeaseDuration,
                "The lock lease duration must be between 1 second and 24 hours.");
        }

        if (RenewInterval is TimeSpan renew && (renew < TimeSpan.FromMilliseconds(100) || renew >= LeaseDuration))
        {
            throw new ArgumentOutOfRangeException(
                nameof(RenewInterval),
                renew,
                "The lock renew interval must be at least 100 milliseconds and shorter than the lease duration; null disables renewal.");
        }
    }
}
