using Motte.AuditLogging;
using Motte.Modularity;

namespace Motte.AspNetCore.AuditLogging;

/// <summary>
/// Adds HTTP request auditing to the pipeline. Adding this module to the graph is the whole setup: the
/// assembly is in the root module's reference closure, so the convention scan discovers
/// <see cref="AuditLoggingPipelineContributor"/> without any host-side assembly list.
/// </summary>
[DependsOn(typeof(MotteAspNetCoreModule), typeof(MotteAuditLoggingModule))]
public sealed class MotteAspNetCoreAuditLoggingModule : MotteModule;
