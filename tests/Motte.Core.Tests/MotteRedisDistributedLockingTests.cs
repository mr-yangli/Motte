using System.Diagnostics;
using Microsoft.Extensions.Options;
using Motte.DistributedLocking;
using Motte.DistributedLocking.QuickRedis;
using QuickRedis;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Exercises the QuickRedis distributed lock against a real Redis target, because mutual exclusion across
/// two independent clients is the property the provider exists for and a stub cannot show.
/// </summary>
/// <remarks>
/// Uses database 13 by default and unique key prefixes, so a shared developer instance keeps its other keys.
/// Override with <c>MOTTE_REDIS_CONNECTION</c>.
/// </remarks>
public sealed class MotteRedisDistributedLockingTests
{
    [Fact]
    public async Task TryAcquire_IsMutuallyExclusive_AndReleaseLetsAnotherClientAcquireImmediately()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var first = Create(static _ => { });
        await using var firstRedis = first.Redis;
        var second = Create(static _ => { }, prefix: first.Prefix);
        await using var secondRedis = second.Redis;

        var held = await first.Lock.TryAcquireAsync("orders:1", default, token);
        Assert.NotNull(held);
        Assert.Equal("orders:1", held!.Name);

        Assert.Null(await second.Lock.TryAcquireAsync("orders:1", default, token));

        // A different name is a different lock.
        await using (var other = await second.Lock.TryAcquireAsync("orders:2", default, token))
        {
            Assert.NotNull(other);
        }

        await held.DisposeAsync();

        await using var reacquired = await second.Lock.TryAcquireAsync("orders:1", default, token);
        Assert.NotNull(reacquired);
    }

    [Fact]
    public async Task Waiter_AcquiresWhenTheHolderReleases_AndGivesUpAfterTheTimeout()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var holder = Create(static _ => { });
        await using var holderRedis = holder.Redis;
        var waiter = Create(static _ => { }, prefix: holder.Prefix);
        await using var waiterRedis = waiter.Redis;
        var held = await holder.Lock.TryAcquireAsync("orders:wait", default, token);
        Assert.NotNull(held);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            Assert.Null(await waiter.Lock.TryAcquireAsync("orders:wait", TimeSpan.FromMilliseconds(200), token));
            stopwatch.Stop();
            Assert.True(
                stopwatch.Elapsed < TimeSpan.FromSeconds(4),
                $"A 200ms wait took {stopwatch.Elapsed}; the provider kept polling after the timeout.");

            var pending = waiter.Lock.TryAcquireAsync("orders:wait", TimeSpan.FromSeconds(5), token).AsTask();
            await Task.Delay(200, token);
            Assert.False(pending.IsCompleted);

            await held!.DisposeAsync();
            var acquired = await pending;
            Assert.NotNull(acquired);
            await acquired!.DisposeAsync();
        }
        finally
        {
            await held!.DisposeAsync();
        }
    }

    [Fact]
    public async Task ExpiredLease_AllowsTakeover_AndTheStaleHolderCannotReleaseTheNewLock()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var first = Create(static options =>
        {
            options.LeaseDuration = TimeSpan.FromSeconds(1);
            options.RenewInterval = null;
        });
        await using var firstRedis = first.Redis;
        var second = Create(
            static options =>
            {
                options.LeaseDuration = TimeSpan.FromSeconds(1);
                options.RenewInterval = null;
            },
            prefix: first.Prefix);
        await using var secondRedis = second.Redis;

        var stale = await first.Lock.TryAcquireAsync("lease:takeover", default, token);
        Assert.NotNull(stale);
        await Task.Delay(1_500, token);

        var takeover = await second.Lock.TryAcquireAsync("lease:takeover", default, token);
        Assert.NotNull(takeover);

        // The stale holder's release compares its owner token; the key now belongs to the successor.
        await stale!.DisposeAsync();
        Assert.Null(await first.Lock.TryAcquireAsync("lease:takeover", default, token));

        await takeover!.DisposeAsync();
        await using var again = await first.Lock.TryAcquireAsync("lease:takeover", default, token);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task Watchdog_RenewsTheLeaseBeyondItsDuration()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var first = Create(static options =>
        {
            options.LeaseDuration = TimeSpan.FromSeconds(2);
            options.RenewInterval = TimeSpan.FromMilliseconds(300);
        });
        await using var firstRedis = first.Redis;
        var second = Create(
            static options =>
            {
                options.LeaseDuration = TimeSpan.FromSeconds(2);
                options.RenewInterval = TimeSpan.FromMilliseconds(300);
            },
            prefix: first.Prefix);
        await using var secondRedis = second.Redis;

        var held = await first.Lock.TryAcquireAsync("renew:watchdog", default, token);
        Assert.NotNull(held);
        try
        {
            await Task.Delay(3_200, token);
            Assert.False(held!.IsLost);
            Assert.Null(await second.Lock.TryAcquireAsync("renew:watchdog", default, token));
        }
        finally
        {
            await held!.DisposeAsync();
        }

        await using var acquired = await second.Lock.TryAcquireAsync("renew:watchdog", default, token);
        Assert.NotNull(acquired);
    }

    [Fact]
    public async Task LostLock_IsReportedAndCancelsTheHandleLostToken()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var first = Create(static options =>
        {
            options.LeaseDuration = TimeSpan.FromSeconds(1);
            options.RenewInterval = TimeSpan.FromMilliseconds(200);
        });
        await using var firstRedis = first.Redis;
        var second = Create(
            static options =>
            {
                options.LeaseDuration = TimeSpan.FromSeconds(1);
                options.RenewInterval = TimeSpan.FromMilliseconds(200);
            },
            prefix: first.Prefix);
        await using var secondRedis = second.Redis;

        var held = await first.Lock.TryAcquireAsync("lost:detection", default, token);
        Assert.NotNull(held);
        try
        {
            using var registration = held!.HandleLostToken.Register(static () => { });
            await firstRedis.DelAsync(first.Prefix + "lost:detection");

            Assert.True(await WaitUntilAsync(() => held.IsLost, TimeSpan.FromSeconds(3), token));
            Assert.True(held.HandleLostToken.IsCancellationRequested);
        }
        finally
        {
            await held!.DisposeAsync();
        }

        await using var reacquired = await second.Lock.TryAcquireAsync("lost:detection", default, token);
        Assert.NotNull(reacquired);
    }

    [Fact]
    public async Task CancellingAnUnboundedWait_ThrowsInsteadOfReturningNull()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var first = Create(static _ => { });
        await using var firstRedis = first.Redis;
        var second = Create(static _ => { }, prefix: first.Prefix);
        await using var secondRedis = second.Redis;
        var held = await first.Lock.TryAcquireAsync("infinite:wait", default, token);
        Assert.NotNull(held);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(200);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await second.Lock.TryAcquireAsync("infinite:wait", Timeout.InfiniteTimeSpan, cts.Token));
        }
        finally
        {
            await held!.DisposeAsync();
        }
    }

    [Fact]
    public async Task Dispose_IsBestEffortWhenTheReleasePathIsGone()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var owner = Create(static _ => { });
        var held = await owner.Lock.TryAcquireAsync("release:failure", default, token);
        Assert.NotNull(held);
        await owner.Redis.DisposeAsync();

        // Release goes through a dead client; the lease is the fallback, so disposal must stay quiet.
        await held!.DisposeAsync();

        await using var cleanup = RedisTarget.Connect();
        await cleanup.DelAsync(owner.Prefix + "release:failure");
    }

    [Fact]
    public async Task DifferentPrefixes_DoNotContendOnTheSameName()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var first = Create(static _ => { });
        await using var firstRedis = first.Redis;
        var second = Create(static _ => { });
        await using var secondRedis = second.Redis;

        await using var firstHeld = await first.Lock.TryAcquireAsync("same:name", default, token);
        await using var secondHeld = await second.Lock.TryAcquireAsync("same:name", default, token);
        Assert.NotNull(firstHeld);
        Assert.NotNull(secondHeld);
    }

    [Fact]
    public async Task Probe_ReportsTheRedisEndpointReady_AndKeepsItsStableName()
    {
        await RedisTarget.SkipUnlessAvailableAsync();
        var token = TestContext.Current.CancellationToken;

        var first = Create(static _ => { });
        await using var firstRedis = first.Redis;
        var probe = new MotteRedisDistributedLockingProbe(first.Lock);

        Assert.Equal("distributed-lock", probe.Name);
        Assert.True((await probe.CheckAsync(token)).IsSuccess);
    }

    static (IRedisClient Redis, IMotteDistributedLock Lock, string Prefix) Create(
        Action<MotteRedisDistributedLockingOptions> configure,
        string? prefix = null)
    {
        var redis = RedisTarget.Connect();
        var options = new MotteRedisDistributedLockingOptions
        {
            KeyPrefix = prefix ?? "motte:test:lock:" + Guid.NewGuid().ToString("N") + ":",
            LeaseDuration = TimeSpan.FromSeconds(5),
            RenewInterval = TimeSpan.FromSeconds(1),
        };
        configure(options);
        return (redis, new QuickRedisMotteDistributedLock(
            redis,
            new OptionsWrapper<MotteRedisDistributedLockingOptions>(options)), options.KeyPrefix!);
    }

    static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50, cancellationToken);
        }

        return condition();
    }
}
