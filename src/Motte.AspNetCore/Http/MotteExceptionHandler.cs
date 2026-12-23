using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Motte.Authorization;
using Motte.Localization;
using Motte.Validation;

namespace Motte.AspNetCore.Http;

/// <summary>Creates the handler.</summary>
public sealed class MotteExceptionHandler(ILogger<MotteExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>Writes the response for <paramref name="exception"/>. Returning false lets the host's own handler run, which is what keeps developer exception pages working.</summary>
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted)
        {
            return false;
        }

        if (exception is MotteValidationException validationException)
        {
            var errors = validationException.Errors
                .Select(error => new MotteValidationError(
                    error.MemberName,
                    error.Code,
                    Localize(httpContext, error.Code, error.Message)))
                .ToArray();
            await MotteApiResponseWriter.WriteFailureAsync(
                httpContext,
                StatusCodes.Status400BadRequest,
                MotteValidationException.ErrorCode,
                Localize(httpContext, MotteValidationException.ErrorCode, MotteValidationException.PublicMessage),
                errors,
                cancellationToken);
            return true;
        }

        if (exception is MotteForbiddenException forbidden)
        {
            // The exception's message is authored for public display; its reason and permission stay in
            // server logs and audit records, never in a 403 envelope.
            await MotteApiResponseWriter.WriteFailureAsync(
                httpContext,
                StatusCodes.Status403Forbidden,
                forbidden.Code,
                Localize(httpContext, forbidden.Code, forbidden.Message),
                cancellationToken: cancellationToken);
            return true;
        }

        if (exception is MotteHttpException httpException)
        {
            if (httpException.StatusCode >= StatusCodes.Status500InternalServerError)
            {
                logger.LogError(
                    exception,
                    "Application HTTP exception. Code: {Code}; TraceId: {TraceId}",
                    httpException.Code,
                    httpContext.TraceIdentifier);
            }

            await MotteApiResponseWriter.WriteFailureAsync(
                httpContext,
                httpException.StatusCode,
                httpException.Code,
                Localize(httpContext, httpException.Code, httpException.PublicMessage),
                cancellationToken: cancellationToken);
            return true;
        }

        if (exception is BadHttpRequestException badRequest
            && badRequest.StatusCode is >= StatusCodes.Status400BadRequest
                and < StatusCodes.Status500InternalServerError)
        {
            var (code, message) = badRequest.StatusCode switch
            {
                StatusCodes.Status413PayloadTooLarge =>
                    ("PayloadTooLarge", "The request body exceeds the allowed size."),
                StatusCodes.Status415UnsupportedMediaType =>
                    ("UnsupportedMediaType", "The request content type is not supported."),
                _ => ("RequestRejected", "The request could not be processed.")
            };
            await MotteApiResponseWriter.WriteFailureAsync(
                httpContext,
                badRequest.StatusCode,
                code,
                Localize(httpContext, code, message),
                cancellationToken: cancellationToken);
            return true;
        }

        logger.LogError(
            exception,
            "Unhandled request exception. TraceId: {TraceId}",
            httpContext.TraceIdentifier);

        await MotteApiResponseWriter.WriteFailureAsync(
            httpContext,
            StatusCodes.Status500InternalServerError,
            "InternalServerError",
            Localize(httpContext, "InternalServerError", "An unexpected error occurred."),
            cancellationToken: cancellationToken);
        return true;
    }

    static string Localize(HttpContext httpContext, string key, string fallback)
    {
        var localizer = httpContext.RequestServices?.GetService<IMotteStringLocalizer>();
        if (localizer is null)
        {
            return fallback;
        }

        var localized = localizer.GetString(key);
        return localized.ResourceNotFound ? fallback : localized.Value;
    }
}
