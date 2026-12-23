namespace Motte.Idempotency.QuickRedis;

/// <summary>Lets the readiness probe reach the Redis client behind the registered store without exposing it.</summary>
internal interface IMotteRedisIdempotencyHealth
{
    ValueTask<bool> PingAsync(CancellationToken cancellationToken);
}
