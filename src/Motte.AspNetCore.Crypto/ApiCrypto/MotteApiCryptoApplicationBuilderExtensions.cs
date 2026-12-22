using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Motte.AspNetCore.Crypto;

/// <summary>Adds negotiated API crypto middleware to an ASP.NET Core pipeline.</summary>
public static class MotteApiCryptoApplicationBuilderExtensions
{
    /// <summary>Adds request/response encryption using the negotiated session key.</summary>
    public static IApplicationBuilder UseMotteApiCrypto(this IApplicationBuilder application)
    {
        ArgumentNullException.ThrowIfNull(application);
        var registered = application.ApplicationServices.GetRequiredService<IServiceProviderIsService>();
        foreach (var service in new[]
                 {
                     typeof(IMotteApiCryptoState),
                     typeof(IAesGcmCryptoProvider),
                     typeof(IRsaCryptoProvider),
                     typeof(Microsoft.Extensions.Options.IOptions<MotteApiCryptoOptions>),
                 })
        {
            if (!registered.IsService(service))
            {
                throw new InvalidOperationException(
                    $"API crypto needs {service.Name} to be registered. Call AddMotteApiCrypto first.");
            }
        }

        return application.UseMiddleware<MotteApiCryptoMiddleware>();
    }

    /// <summary>Adds login password-field unwrapping middleware.</summary>
    public static IApplicationBuilder UseMottePasswordFieldCrypto(this IApplicationBuilder application)
    {
        ArgumentNullException.ThrowIfNull(application);
        var registered = application.ApplicationServices.GetRequiredService<IServiceProviderIsService>();
        foreach (var service in new[]
                 {
                     typeof(IMotteApiCryptoState),
                     typeof(IRsaCryptoProvider),
                     typeof(Microsoft.Extensions.Options.IOptions<MotteApiCryptoOptions>),
                 })
        {
            if (!registered.IsService(service))
            {
                throw new InvalidOperationException(
                    $"Password field crypto needs {service.Name} to be registered. Call AddMotteApiCrypto first.");
            }
        }

        return application.UseMiddleware<MottePasswordFieldCryptoMiddleware>();
    }
}
