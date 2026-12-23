namespace Motte.Idempotency.QuickRedis;

/// <summary>Options for the QuickRedis backed idempotency store.</summary>
/// <remarks>
/// Bound from <c>Motte:Idempotency:Redis</c>. A <see cref="ConnectionString"/> there is all a standalone
/// deployment needs; a host with another topology (replica set, sentinel, cluster) builds the client
/// itself and calls <c>AddMotteRedisIdempotency</c> with it.
/// </remarks>
public sealed class MotteRedisIdempotencyOptions
{
    /// <summary>
    /// Connection string of a standalone Redis server. When set, <see cref="MotteIdempotencyQuickRedisModule"/>
    /// owns the client and its connection pool is disposed with the host.
    /// </summary>
    /// <remarks>
    /// A credential inside it is a secret: keep it under <c>ConnectionStrings</c> or a protected source and
    /// leave this property for development settings.
    /// </remarks>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// The key prefix that namespaces every idempotency record, so a shared Redis database never lets two
    /// applications read, replay or release each other's keys.
    /// </summary>
    /// <remarks>
    /// Left unset, the prefix carries the entry assembly's name. A constant default would let two Motte
    /// applications pointing at one Redis database replay each other's stored responses.
    /// </remarks>
    public string? KeyPrefix { get; set; }

    /// <summary>The prefix actually used, derived from the application name when unset.</summary>
    public string ResolveKeyPrefix()
        => !string.IsNullOrWhiteSpace(KeyPrefix)
            ? KeyPrefix
            : "motte:" + (System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "app") + ":idempotency:";

    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ResolveKeyPrefix());
    }
}
