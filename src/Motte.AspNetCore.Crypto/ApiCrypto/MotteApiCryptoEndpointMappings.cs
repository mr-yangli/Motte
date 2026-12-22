using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Motte.AspNetCore.Crypto;

/// <summary>Maps the public-key and session negotiation endpoints.</summary>
public static class MotteApiCryptoEndpointMappings
{
    /// <summary>Maps <c>GET /api/crypto/public-key</c> and <c>POST /api/crypto/session</c>.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(
                "/api/crypto/public-key",
                async (
                    HttpContext httpContext,
                    IRsaCryptoProvider rsaCryptoProvider,
                    IMotteApiCryptoState cryptoState,
                    Microsoft.Extensions.Options.IOptions<MotteApiCryptoOptions> options) =>
                {
                    var dto = new CryptoPublicKeyDto
                    {
                        PublicKey = await rsaCryptoProvider.GetPublicKeyPemAsync(httpContext.RequestAborted),
                        KeyVersion = options.Value.KeyVersion,
                        Enabled = await cryptoState.IsEnabledAsync(httpContext.RequestAborted),
                    };
                    return Microsoft.AspNetCore.Http.Results.Json(
                        Motte.AspNetCore.Http.MotteApiEnvelope<CryptoPublicKeyDto>.Succeeded(
                            dto,
                            httpContext.TraceIdentifier));
                })
            .AllowAnonymous()
            .WithMetadata(new MotteSkipEncryptAttribute());

        endpoints.MapPost(
                "/api/crypto/session",
                async (HttpContext httpContext, ICryptoSessionService cryptoSessionService) =>
                {
                    CreateCryptoSessionInput? input;
                    try
                    {
                        input = await httpContext.Request.ReadFromJsonAsync<CreateCryptoSessionInput>(
                            httpContext.RequestAborted);
                    }
                    catch (System.Text.Json.JsonException)
                    {
                        input = null;
                    }

                    if (input is null || string.IsNullOrWhiteSpace(input.EncryptedKey))
                    {
                        await Motte.AspNetCore.Http.MotteApiResponseWriter.WriteFailureAsync(
                            httpContext,
                            StatusCodes.Status400BadRequest,
                            CryptoErrorCodes.DecryptFailed,
                            "encryptedKey is required.",
                            cancellationToken: httpContext.RequestAborted);
                        return;
                    }

                    try
                    {
                        var result = await cryptoSessionService.CreateSessionAsync(
                            input.EncryptedKey,
                            httpContext.RequestAborted);
                        var dto = new CryptoSessionDto
                        {
                            KeyId = result.KeyId,
                            ExpiresAt = result.ExpiresAt,
                        };
                        await httpContext.Response.WriteAsJsonAsync(
                            Motte.AspNetCore.Http.MotteApiEnvelope<CryptoSessionDto>.Succeeded(
                                dto,
                                httpContext.TraceIdentifier),
                            httpContext.RequestAborted);
                    }
                    catch (Motte.AspNetCore.Http.MotteHttpException exception)
                    {
                        await Motte.AspNetCore.Http.MotteApiResponseWriter.WriteFailureAsync(
                            httpContext,
                            exception.StatusCode,
                            exception.Code,
                            exception.PublicMessage,
                            cancellationToken: httpContext.RequestAborted);
                    }
                })
            .RequireAuthorization()
            .WithMetadata(new MotteSkipEncryptAttribute());
    }
}
