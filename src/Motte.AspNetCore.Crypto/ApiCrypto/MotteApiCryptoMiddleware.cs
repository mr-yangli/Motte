using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Motte.AspNetCore.Http;

namespace Motte.AspNetCore.Crypto;

/// <summary>
/// Negotiated API encryption middleware. When enabled, all non-exempt endpoints require a valid
/// <c>X-Crypto-Key</c> session and <c>X-Crypto-Timestamp</c>; JSON request bodies must be base64 AES-GCM
/// ciphertext and JSON responses are encrypted with the same session key.
/// </summary>
public sealed class MotteApiCryptoMiddleware(
    RequestDelegate next,
    IOptions<MotteApiCryptoOptions> options,
    IMotteApiCryptoState cryptoState,
    IAesGcmCryptoProvider aesCryptoProvider,
    TimeProvider timeProvider,
    ILogger<MotteApiCryptoMiddleware> logger)
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>Gets the logger; defaults to a no-op logger.</summary>
    public ILogger<MotteApiCryptoMiddleware> Logger { get; set; } = logger ?? NullLogger<MotteApiCryptoMiddleware>.Instance;

    /// <summary>Processes request decryption and response encryption.</summary>
    public async Task InvokeAsync(HttpContext context, ICryptoSessionService cryptoSessionService)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(cryptoSessionService);

        if (!await cryptoState.IsEnabledAsync(context.RequestAborted).ConfigureAwait(false)
            || IsExempt(context, options.Value))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var mode = context.GetEndpoint()?.Metadata.GetMetadata<MotteEncryptAttribute>()?.Mode ?? CryptoMode.Both;
        var decryptRequest = mode is CryptoMode.Both or CryptoMode.RequestOnly;
        var encryptResponse = mode is CryptoMode.Both or CryptoMode.ResponseOnly;

        var sessionKey = await GetSessionKeyAsync(context, cryptoSessionService).ConfigureAwait(false);
        if (sessionKey is null)
        {
            await WriteErrorAsync(
                context,
                StatusCodes.Status401Unauthorized,
                CryptoErrorCodes.KeyExpired,
                "Session key is missing, expired or does not belong to the current user.").ConfigureAwait(false);
            return;
        }

        if (!IsTimestampValid(context, options.Value))
        {
            await WriteErrorAsync(
                context,
                StatusCodes.Status400BadRequest,
                CryptoErrorCodes.TimestampSkew,
                "Request timestamp is missing or out of tolerance.").ConfigureAwait(false);
            return;
        }

        if (decryptRequest && HasJsonBody(context.Request))
        {
            var bodyText = string.Empty;
            using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true))
            {
                bodyText = (await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false)).Trim();
            }

            if (bodyText.Length > 0)
            {
                if (bodyText[0] is '{' or '[')
                {
                    await WriteErrorAsync(
                        context,
                        StatusCodes.Status400BadRequest,
                        CryptoErrorCodes.PlaintextRejected,
                        "This endpoint requires an encrypted request body.").ConfigureAwait(false);
                    return;
                }

                byte[] plain;
                try
                {
                    plain = aesCryptoProvider.Decrypt(sessionKey, Convert.FromBase64String(bodyText));
                }
                catch (Exception exception) when (exception is FormatException or CryptographicException)
                {
                    Logger.LogWarning(exception, "ApiCrypto request decryption failed for {Path}.", context.Request.Path);
                    await WriteErrorAsync(
                        context,
                        StatusCodes.Status400BadRequest,
                        CryptoErrorCodes.DecryptFailed,
                        "Failed to decrypt the request body.").ConfigureAwait(false);
                    return;
                }

                context.Request.Body = new MemoryStream(plain);
                context.Request.ContentLength = plain.Length;
            }
            else
            {
                context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(bodyText));
                context.Request.ContentLength = 0;
            }
        }

        if (!encryptResponse)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        if (buffer.Length == 0 || !IsJsonResponse(context.Response.ContentType))
        {
            buffer.Position = 0;
            context.Response.ContentLength = buffer.Length;
            await buffer.CopyToAsync(originalBody, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        var encrypted = aesCryptoProvider.Encrypt(sessionKey, buffer.ToArray());
        var payload = Encoding.UTF8.GetBytes(Convert.ToBase64String(encrypted));
        context.Response.ContentType = "application/json";
        context.Response.ContentLength = payload.Length;
        context.Response.Headers[CryptoHttpHeaders.Encrypted] = "true";
        context.Response.Headers.Remove("ETag");
        context.Response.Headers.Remove("Content-MD5");
        await originalBody.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
    }

    private static bool IsExempt(HttpContext context, MotteApiCryptoOptions options)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata?.GetMetadata<MotteSkipEncryptAttribute>() is not null)
        {
            return true;
        }

        if (context.WebSockets.IsWebSocketRequest
            || string.Equals(context.Request.Headers.Upgrade.ToString(), "websocket", StringComparison.OrdinalIgnoreCase)
            || (context.Request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return true;
        }

        var path = context.Request.Path.Value;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        foreach (var prefix in options.CryptoExcludedPaths)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasJsonBody(HttpRequest request)
        => request.ContentLength is > 0
            && !IsMultipart(request.ContentType)
            && (string.IsNullOrEmpty(request.ContentType)
                || request.ContentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase));

    private static bool IsJsonResponse(string? contentType)
        => contentType is not null && contentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase);

    private static bool IsMultipart(string? contentType)
        => contentType is not null && contentType.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase);

    private static async ValueTask<byte[]?> GetSessionKeyAsync(
        HttpContext context,
        ICryptoSessionService sessionService)
    {
        var keyId = context.Request.Headers[CryptoHttpHeaders.KeyId].ToString();
        if (string.IsNullOrWhiteSpace(keyId))
        {
            return null;
        }

        var entry = await sessionService.GetSessionKeyAsync(keyId, context.RequestAborted).ConfigureAwait(false);
        if (entry is null || entry.Length != 32)
        {
            return null;
        }

        return entry;
    }

    private bool IsTimestampValid(HttpContext context, MotteApiCryptoOptions settings)
    {
        var header = context.Request.Headers[CryptoHttpHeaders.Timestamp].ToString();
        if (!long.TryParse(header, out var seconds))
        {
            return false;
        }

        DateTimeOffset requestTime;
        try
        {
            requestTime = DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        var skew = Math.Abs((timeProvider.GetUtcNow() - requestTime).TotalSeconds);
        return skew <= settings.TimestampToleranceSeconds;
    }

    private static async Task WriteErrorAsync(
        HttpContext context,
        int statusCode,
        string code,
        string message)
        => await MotteApiResponseWriter.WriteFailureAsync(
            context,
            statusCode,
            code,
            message,
            cancellationToken: context.RequestAborted).ConfigureAwait(false);

    private static bool IsEncryptedPayload(byte[] payload)
        => payload.Length >= NonceSize + TagSize;
}
