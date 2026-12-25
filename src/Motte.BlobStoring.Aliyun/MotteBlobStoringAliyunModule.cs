using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Health;
using Motte.Modularity;
using Motte.Options;

namespace Motte.BlobStoring.Aliyun;

/// <summary>Registers the Aliyun OSS provider, its options and its readiness probe.</summary>
[DependsOn(typeof(MotteBlobStoringModule))]
public sealed class MotteBlobStoringAliyunModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Bind<MotteAliyunBlobOptions>(MotteAliyunBlobOptions.SectionName)
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        context.Services.AddHttpClient();
        context.Services.TryAddSingleton<IMotteAliyunOssClientFactory, MotteAliyunOssClientFactory>();
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMotteBlobProvider, MotteAliyunBlobProvider>());
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMotteDependencyProbe, MotteAliyunBlobProbe>());
    }
}
