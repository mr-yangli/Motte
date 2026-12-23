using Microsoft.Extensions.DependencyInjection;
using Motte.Idempotency;
using Motte.Modularity;
using Motte.Options;

namespace Motte.Idempotency.QuickRedis;

/// <summary>
/// Adapts the idempotency store contract to QuickRedis, so keys and replay responses survive process
/// restarts and are shared across nodes.
/// </summary>
/// <remarks>
/// <para>
/// Two ways to wire it, and configuration is the shorter one: a <c>ConnectionString</c> under
/// <c>Motte:Idempotency:Redis</c> registers a standalone client here, so the host writes no registration
/// at all. A host that needs another topology calls <c>AddMotteRedisIdempotency</c> itself, and the option
/// values still come from that same section.
/// </para>
/// <para>
/// Redis cannot join the database transaction of the business write the way the QuickSql store does. When
/// an ambient unit of work is active the completion is persisted from its post-commit phase, so a rolled
/// back request never leaves a replayable answer behind; a crash between the commit and that write leaves
/// the key claimed until its lease expires and the retry runs the operation again.
/// </para>
/// </remarks>
public sealed class MotteIdempotencyQuickRedisModule : MotteModule
{
    /// <summary>Configuration section holding both the provider options and, optionally, its connection string.</summary>
    public const string SectionName = "Motte:Idempotency:Redis";

    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Bind<MotteRedisIdempotencyOptions>(SectionName)
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        // A configured connection string is enough to wire the provider. Checking the section directly
        // rather than the bound options is deliberate: this runs while the container is still being built.
        var connectionString = context.Configuration?[SectionName + ":ConnectionString"];
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            context.Services.AddMotteRedisIdempotency(connectionString);
        }
    }

    /// <inheritdoc />
    public override ValueTask OnPreApplicationInitializationAsync(
        MotteApplicationContext context,
        CancellationToken cancellationToken)
    {
        // Being in the graph without a store is a silent no-op: the idempotency middleware only turns on when
        // a store is present. Checked before the host takes traffic, not during composition, because a host
        // may call AddMotteRedisIdempotency after AddMotteApplication.
        using var scope = context.Services.CreateScope();
        if (scope.ServiceProvider.GetService<IMotteIdempotencyStore>() is null)
        {
            throw new InvalidOperationException(
                $"MotteIdempotencyQuickRedisModule is in the module graph but no IMotteIdempotencyStore is registered. " +
                $"Set {SectionName}:ConnectionString, or call AddMotteRedisIdempotency on the host service collection.");
        }

        return ValueTask.CompletedTask;
    }
}
