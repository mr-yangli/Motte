using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Health;
using Motte.Modularity;
using Motte.Options;

namespace Motte.BlobStoring.Minio;

/// <summary>Registers the MinIO provider, its options and its readiness probe.</summary>
[DependsOn(typeof(MotteBlobStoringModule))]
public sealed class MotteBlobStoringMinioModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Bind<MotteMinioBlobOptions>(MotteMinioBlobOptions.SectionName)
            .ValidateByThrowing(static options => options.Validate())
            .ValidateOnStart();

        context.Services.AddHttpClient();
        context.Services.TryAddSingleton<IMotteMinioClientFactory, MotteMinioClientFactory>();
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMotteBlobProvider, MotteMinioBlobProvider>());
        context.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IMotteDependencyProbe, MotteMinioBlobProbe>());
    }
}
