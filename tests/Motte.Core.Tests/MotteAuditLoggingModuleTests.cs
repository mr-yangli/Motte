using Microsoft.Extensions.DependencyInjection;
using Motte.AspNetCore;
using Motte.AspNetCore.AuditLogging;
using Motte.Modularity;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the module opt-in for HTTP auditing: referencing the audit module is enough, with no host-side
/// assembly list.
/// </summary>
public sealed class MotteAuditLoggingModuleTests
{
    [Fact]
    public void AddingTheModuleRegistersThePipelineContributor()
    {
        var services = new ServiceCollection();
        services.AddMotteApplication<AuditModuleHostModule>();

        Assert.Contains(
            services,
            static descriptor =>
                descriptor.ServiceType == typeof(IMottePipelineContributor)
                && descriptor.ImplementationType == typeof(AuditLoggingPipelineContributor));
    }

    [DependsOn(typeof(MotteAspNetCoreAuditLoggingModule))]
    sealed class AuditModuleHostModule : MotteModule;
}
