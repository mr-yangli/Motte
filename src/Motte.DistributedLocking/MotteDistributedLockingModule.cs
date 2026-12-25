using Motte.Modularity;

namespace Motte.DistributedLocking;

/// <summary>
/// Declares the distributed lock contract. The module deliberately registers no implementation.
/// </summary>
/// <remarks>
/// <para>
/// A lock provider is a deployment decision, like the cache: a single-process substitute looks correct
/// until a second node starts and both believe they hold the lock. Choosing one inside the framework would
/// make the multi-node case silently wrong, so the host wires a provider and this module provides nothing.
/// </para>
/// <para>
/// A host that references a provider without configuring it fails at resolution (or at application
/// initialization for providers that require configuration) instead of falling back to a node-local lock.
/// </para>
/// </remarks>
public sealed class MotteDistributedLockingModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        // Contracts only: nothing to register, and no provider chosen on the host's behalf.
    }
}
