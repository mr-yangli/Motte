using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Motte.AspNetCore.Crypto;

/// <summary>Registers the negotiated API crypto services.</summary>
public static class MotteApiCryptoServiceCollectionExtensions
{
    /// <summary>
    /// Registers options, providers, session management, and backend cache for API crypto.
    /// The host must also register an <see cref="Motte.Caching.IMotteCache"/> implementation.
    /// </summary>
    public static IServiceCollection AddMotteApiCrypto(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<MotteApiCryptoOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<MotteApiCryptoOptions>()
            .Bind(configuration.GetSection(MotteApiCryptoOptions.SectionName))
            .Validate(
                static value => value.SessionKeyTtlMinutes is > 0 and <= 24 * 60,
                "SessionKeyTtlMinutes must be between 1 and 1440.")
            .Validate(
                static value => value.TimestampToleranceSeconds is > 0 and <= 3600,
                "TimestampToleranceSeconds must be between 1 and 3600.")
            .Validate(
                static value => value.MaxBufferBytes is > 0,
                "MaxBufferBytes must be positive.")
            .ValidateOnStart();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton<IMotteApiCryptoState, MotteApiCryptoState>();
        services.TryAddSingleton<IAesGcmCryptoProvider, MotteAesGcmCryptoProvider>();
        services.TryAddSingleton<IRsaCryptoProvider, RsaCryptoProvider>();
        services.TryAddScoped<ICryptoSessionService, CryptoSessionService>();
        return services;
    }

    /// <summary>Registers API crypto with defaults and optional options overrides.</summary>
    public static IServiceCollection AddMotteApiCrypto(
        this IServiceCollection services,
        Action<MotteApiCryptoOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<MotteApiCryptoOptions>();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton<IMotteApiCryptoState, MotteApiCryptoState>();
        services.TryAddSingleton<IAesGcmCryptoProvider, MotteAesGcmCryptoProvider>();
        services.TryAddSingleton<IRsaCryptoProvider, RsaCryptoProvider>();
        services.TryAddScoped<ICryptoSessionService, CryptoSessionService>();
        return services;
    }
}
