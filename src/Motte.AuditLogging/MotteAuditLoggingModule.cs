using Motte.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Data;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.QuickSql;
using Motte.Security;

namespace Motte.AuditLogging;

/// <summary>
/// Registers operation and entity-change auditing on top of the QuickSql conventions.
/// </summary>
[DependsOn(
    typeof(MotteDataModule),
    typeof(MotteSecurityModule),
    typeof(MotteMultiTenancyAbstractionsModule),
    typeof(MotteQuickSqlModule))]
public sealed class MotteAuditLoggingModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        var services = context.Services;
        context.Bind<MotteAuditLoggingOptions>()
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        services.TryAddSingleton<IMotteAuditValueRedactor, MotteAuditValueRedactor>();

        // One scoped instance serves as the change sink, the writer, and the unit of work participant.
        services.TryAddScoped<MotteAuditLogWriter>();
        services.TryAddScoped<IMotteAuditLogWriter>(static provider => provider.GetRequiredService<MotteAuditLogWriter>());
        services.TryAddScoped<IMotteEntityChangeSink>(static provider => provider.GetRequiredService<MotteAuditLogWriter>());
        services.TryAddScoped<IMotteAuditLogQueryService, MotteAuditLogQueryService>();
    }
}
