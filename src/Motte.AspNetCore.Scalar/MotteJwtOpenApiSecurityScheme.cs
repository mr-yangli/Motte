using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Motte.AspNetCore.Scalar;

/// <summary>
/// Publishes the bearer security scheme when bearer authentication is registered.
/// </summary>
/// <remarks>
/// Declaring the scheme is what lets a documentation UI send a usable <c>Authorization</c> header;
/// pre-filling a token without a declared scheme would document an API that clients cannot authenticate
/// against. Only the scheme is contributed: which operations require it comes from endpoint metadata.
/// A host without bearer authentication keeps its document free of a security scheme it does not enforce.
/// </remarks>
public sealed class MotteJwtOpenApiSecurityScheme : IOpenApiDocumentTransformer
{
    /// <summary>Name the security scheme is registered under.</summary>
    public const string Name = "bearer";

    const string BearerScheme = "Bearer";

    /// <inheritdoc />
    public async Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        var schemes = context.ApplicationServices.GetService<IAuthenticationSchemeProvider>();
        if (schemes is null || await schemes.GetSchemeAsync(BearerScheme) is null)
        {
            return;
        }

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[Name] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Name = "Authorization",
            Description = "Send the JWT access token as a bearer token.",
        };
    }
}
