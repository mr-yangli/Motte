using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Motte.AspNetCore.Http;

namespace Motte.AspNetCore.Crypto;

/// <summary>
/// Unwraps RSA-OAEP encrypted password fields on login requests before model binding.
/// Supports JSON bodies (the Motte login endpoint) on configured <see cref="MotteApiCryptoOptions.PasswordCryptoPaths"/>.
/// </summary>
public sealed class MottePasswordFieldCryptoMiddleware(
    RequestDelegate next,
    IOptions<MotteApiCryptoOptions> options,
    IMotteApiCryptoState cryptoState,
    IRsaCryptoProvider rsaCryptoProvider,
    ILogger<MottePasswordFieldCryptoMiddleware> logger)
{
    private const string PrefixHint = "enc:v1:<keyVersion>:<base64>";

    /// <summary>Processes requests carrying wrapped password fields.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsTargetRequest(context.Request, options.Value))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        string bodyText;
        using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true))
        {
            bodyText = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(bodyText))
        {
            await RestoreBodyAsync(context, bodyText).ConfigureAwait(false);
            await next(context).ConfigureAwait(false);
            return;
        }

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(bodyText) as JsonObject;
        }
        catch (JsonException)
        {
            root = null;
        }

        if (root is null)
        {
            await RestoreBodyAsync(context, bodyText).ConfigureAwait(false);
            await next(context).ConfigureAwait(false);
            return;
        }

        var enabled = await cryptoState.IsEnabledAsync(context.RequestAborted).ConfigureAwait(false);
        var rewritten = false;

        foreach (var property in root.ToArray())
        {
            if (!IsPasswordField(property.Key) || property.Value is not JsonValue value
                || !value.TryGetValue<string>(out var fieldValue) || string.IsNullOrEmpty(fieldValue))
            {
                continue;
            }

            if (!EncryptedPasswordField.IsWrapped(fieldValue))
            {
                if (enabled && options.Value.RequireEncryptedPassword)
                {
                    logger.LogWarning(
                        "Rejected plaintext {Field} on {Path}; API crypto is enabled and encrypted passwords are required.",
                        property.Key,
                        context.Request.Path);
                    await MotteApiResponseWriter.WriteFailureAsync(
                        context,
                        StatusCodes.Status400BadRequest,
                        CryptoErrorCodes.PlaintextRejected,
                        $"{property.Key} must be sent encrypted as {PrefixHint}.",
                        cancellationToken: context.RequestAborted).ConfigureAwait(false);
                    return;
                }

                continue;
            }

            if (!EncryptedPasswordField.TryUnwrap(fieldValue, out var keyVersion, out var encryptedBase64))
            {
                await MotteApiResponseWriter.WriteFailureAsync(
                    context,
                    StatusCodes.Status400BadRequest,
                    CryptoErrorCodes.DecryptFailed,
                    $"Malformed encrypted {property.Key}: expected {PrefixHint}.",
                    cancellationToken: context.RequestAborted).ConfigureAwait(false);
                return;
            }

            if (!string.Equals(keyVersion, options.Value.KeyVersion, StringComparison.Ordinal))
            {
                await MotteApiResponseWriter.WriteFailureAsync(
                    context,
                    StatusCodes.Status400BadRequest,
                    CryptoErrorCodes.DecryptFailed,
                    $"{property.Key} was encrypted with an outdated public key (v{keyVersion}, current v{options.Value.KeyVersion}); refresh the public key and retry.",
                    cancellationToken: context.RequestAborted).ConfigureAwait(false);
                return;
            }

            string plain;
            try
            {
                var plainBytes = await rsaCryptoProvider.DecryptAsync(encryptedBase64, context.RequestAborted)
                    .ConfigureAwait(false);
                plain = Encoding.UTF8.GetString(plainBytes);
            }
            catch (Exception exception) when (exception is FormatException or CryptographicException)
            {
                logger.LogWarning(exception, "Failed to decrypt the {Field} field on {Path}.", property.Key, context.Request.Path);
                await MotteApiResponseWriter.WriteFailureAsync(
                    context,
                    StatusCodes.Status400BadRequest,
                    CryptoErrorCodes.DecryptFailed,
                    $"Failed to decrypt {property.Key}.",
                    cancellationToken: context.RequestAborted).ConfigureAwait(false);
                return;
            }

            root[property.Key] = JsonValue.Create(plain);
            rewritten = true;
        }

        if (!rewritten)
        {
            await RestoreBodyAsync(context, bodyText).ConfigureAwait(false);
            await next(context).ConfigureAwait(false);
            return;
        }

        var newBody = Encoding.UTF8.GetBytes(root.ToJsonString());
        context.Request.Body = new MemoryStream(newBody);
        context.Request.ContentLength = newBody.Length;
        await next(context).ConfigureAwait(false);
    }

    private static bool IsTargetRequest(HttpRequest request, MotteApiCryptoOptions options)
      => HttpMethods.IsPost(request.Method)
          && request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true
          && options.PasswordCryptoPaths.Any(path =>
              string.Equals(path, request.Path.Value, StringComparison.OrdinalIgnoreCase));

    private static bool IsPasswordField(string key)
        => string.Equals(key, "password", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "newPassword", StringComparison.OrdinalIgnoreCase);

    private static async Task RestoreBodyAsync(HttpContext context, string bodyText)
    {
        var bytes = Encoding.UTF8.GetBytes(bodyText);
        context.Request.Body = new MemoryStream(bytes);
        context.Request.ContentLength = bytes.Length;
        await Task.CompletedTask.ConfigureAwait(false);
    }
}
