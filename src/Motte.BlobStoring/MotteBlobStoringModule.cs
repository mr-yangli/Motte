using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Modularity;
using Motte.Security;
using Motte.Uow;

namespace Motte.BlobStoring;

/// <summary>
/// Registers object storage: the service, the local provider and the framework's own grant rule.
/// </summary>
/// <remarks>
/// Everything here is registered through <c>TryAdd</c> so a host that wants a different provider, a stricter rule,
/// or its own storage implementation can put it in first. The convention scan would also find these types, but the
/// option section and its start-up validation belong to the module, and an explicit line is where that lives.
/// </remarks>
[DependsOn(typeof(MotteSecurityModule), typeof(MotteUowModule))]
public sealed class MotteBlobStoringModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Services.TryAddSingleton(TimeProvider.System);
        context.Services.TryAddSingleton<IMotteBlobProvider, LocalMotteBlobProvider>();
        context.Services.TryAddScoped<IMotteBlobStorage, MotteBlobStorage>();
        context.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IMotteBlobGrantEvaluator, MotteCreatorGrantEvaluator>());

        context.Bind<MotteBlobStoringOptions>(MotteBlobStoringOptions.SectionName)
            .Validate(
                static options =>
                {
                    foreach (var container in options.Containers)
                    {
                        if (!MotteBlobKey.IsSafeContainer(container.Name))
                        {
                            return false;
                        }
                    }

                    return options.DefaultProvider != MotteBlobStoringOptions.LocalProviderName
                        || !string.IsNullOrWhiteSpace(options.LocalRoot);
                },
                "Motte:BlobStoring needs safe container names, and a LocalRoot while the local provider is the default.")
            .ValidateOnStart();
    }
}
