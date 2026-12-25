using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Health;
using Motte.Modularity;
using Motte.Options;

namespace Motte.Sms.Aliyun;

/// <summary>Registers the Aliyun SMS sender, its options and its readiness probe.</summary>
[DependsOn(typeof(MotteSmsModule))]
public sealed class MotteSmsAliyunModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Bind<MotteAliyunSmsOptions>(MotteAliyunSmsOptions.SectionName)
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        context.Services.TryAddSingleton(TimeProvider.System);
        context.Services.TryAddSingleton<IMotteAliyunSmsClientFactory, MotteAliyunSmsClientFactory>();
        context.Services.TryAddSingleton<IMotteSmsSender, MotteAliyunSmsSender>();
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMotteDependencyProbe, MotteAliyunSmsProbe>());
    }
}
