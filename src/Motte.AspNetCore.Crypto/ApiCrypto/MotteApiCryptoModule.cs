using Motte.Modularity;

namespace Motte.AspNetCore.Crypto;

/// <summary>Registers negotiated API crypto from the <c>Motte:ApiCrypto</c> section and contributes its middleware.</summary>
[DependsOn(typeof(MotteAspNetCoreModule))]
public sealed class MotteApiCryptoModule : MotteModule
{
    /// <inheritdoc />
    public override void ConfigureServices(MotteModuleContext context)
    {
        if (context.Configuration is { } configuration)
        {
            context.Services.AddMotteApiCrypto(configuration);
        }
        else
        {
            context.Services.AddMotteApiCrypto();
        }
    }
}
