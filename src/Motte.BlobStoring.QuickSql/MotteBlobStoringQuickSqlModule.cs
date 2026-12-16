using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Motte.Modularity;
using Motte.QuickSql;

namespace Motte.BlobStoring.QuickSql;

/// <summary>
/// Contributes the metadata table and wires the store that reads it.
/// </summary>
[DependsOn(typeof(MotteBlobStoringModule), typeof(MotteQuickSqlModule))]
public sealed class MotteBlobStoringQuickSqlModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        context.Services.TryAddScoped<IMotteBlobMetadataStore, MotteQuickSqlBlobMetadataStore>();
    }
}
