using Motte.Modularity;

namespace Motte.Sms;

/// <summary>
/// Declares the SMS contract. The module deliberately registers no sender.
/// </summary>
/// <remarks>
/// <para>
/// A sender is an external dependency, like a cache or a lock provider. Choosing one inside the framework
/// would either send real messages without the host noticing or silently drop verification codes into a
/// no-op implementation, so the host explicitly wires a provider module.
/// </para>
/// <para>
/// A host that references a provider without configuring it fails at resolution instead of falling back to
/// a local sender.
/// </para>
/// </remarks>
public sealed class MotteSmsModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        // Contracts only: nothing to register, and no provider chosen on the host's behalf.
    }
}
