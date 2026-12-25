using Microsoft.Extensions.DependencyInjection;
using Motte.Modularity;
using Motte.Options;

namespace Motte.DistributedLocking.QuickRedis;

/// <summary>
/// Adapts the distributed lock contract to QuickRedis, so one critical section runs on a single instance
/// at a time across the nodes sharing the deployment.
/// </summary>
/// <remarks>
/// <para>
/// Two ways to wire it, and configuration is the shorter one: a <c>ConnectionString</c> under
/// <c>Motte:DistributedLocking:Redis</c> registers a standalone client here, so the host writes no
/// registration at all. A host that needs another topology calls <c>AddMotteRedisDistributedLocking</c>
/// itself, and the option values still come from that same section.
/// </para>
/// <para>
/// Being in the graph without a provider is an initialization failure, not a silent no-op: a caller that
/// asks for a lock got one because its module was wired, and failing later on the first critical section
/// would be the worst place to discover a missing connection string.
/// </para>
/// </remarks>
[DependsOn(typeof(MotteDistributedLockingModule))]
public sealed class MotteDistributedLockingQuickRedisModule : MotteModule
{
    /// <summary>Configuration section holding both the provider options and, optionally, its connection string.</summary>
    public const string SectionName = "Motte:DistributedLocking:Redis";

    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Bind<MotteRedisDistributedLockingOptions>(SectionName)
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        // A configured connection string is enough to wire the provider. Checking the section directly
        // rather than the bound options is deliberate: this runs while the container is still being built.
        var connectionString = context.Configuration?[SectionName + ":ConnectionString"];
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            context.Services.AddMotteRedisDistributedLocking(connectionString);
        }
    }

    /// <inheritdoc />
    public override ValueTask OnPreApplicationInitializationAsync(
        MotteApplicationContext context,
        CancellationToken cancellationToken)
    {
        // Checked before the host takes traffic, not during composition, because a host may call
        // AddMotteRedisDistributedLocking after AddMotteApplication.
        using var scope = context.Services.CreateScope();
        if (scope.ServiceProvider.GetService<IMotteDistributedLock>() is null)
        {
            throw new InvalidOperationException(
                $"MotteDistributedLockingQuickRedisModule is in the module graph but no IMotteDistributedLock is registered. " +
                $"Set {SectionName}:ConnectionString, or call AddMotteRedisDistributedLocking on the host service collection.");
        }

        return ValueTask.CompletedTask;
    }
}
