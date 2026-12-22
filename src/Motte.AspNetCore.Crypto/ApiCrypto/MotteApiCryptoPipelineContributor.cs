using Microsoft.AspNetCore.Builder;

namespace Motte.AspNetCore.Crypto;

/// <summary>Contributes negotiated API crypto and password-field crypto to the Motte pipeline.</summary>
public sealed class MotteApiCryptoPipelineContributor : IMottePipelineContributor
{
    /// <inheritdoc />
    public int Order => MottePipelineOrder.ApiCrypto;

    /// <inheritdoc />
    public void Configure(MottePipelineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.IsEnabled(null, typeof(IAesGcmCryptoProvider)))
        {
            return;
        }

        context.Application.UseMottePasswordFieldCrypto();
        context.Application.UseMotteApiCrypto();
        context.MapEndpoints(MotteApiCryptoEndpointMappings.Map);
    }
}
