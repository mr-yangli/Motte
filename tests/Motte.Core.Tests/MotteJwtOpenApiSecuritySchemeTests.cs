using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Motte.AspNetCore.Scalar;
using Xunit;

namespace Motte.Core.Tests;

public sealed class MotteJwtOpenApiSecuritySchemeTests
{
    [Fact]
    public async Task TransformerPublishesTheSchemeOnlyWhenBearerAuthenticationIsRegistered()
    {
        using var withoutAuthentication = new ServiceCollection().BuildServiceProvider();
        var noAuthentication = await TransformAsync(withoutAuthentication);
        Assert.Null(noAuthentication.Components);

        using var withoutBearer = new ServiceCollection()
            .AddAuthentication()
            .Services
            .BuildServiceProvider();
        var noBearer = await TransformAsync(withoutBearer);
        Assert.Null(noBearer.Components);

        using var withBearer = new ServiceCollection()
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer()
            .Services
            .BuildServiceProvider();
        var bearer = await TransformAsync(withBearer);
        Assert.NotNull(bearer.Components?.SecuritySchemes);
        Assert.True(bearer.Components!.SecuritySchemes!.ContainsKey(MotteJwtOpenApiSecurityScheme.Name));
    }

    static async Task<OpenApiDocument> TransformAsync(IServiceProvider services)
    {
        var document = new OpenApiDocument();
        var context = new OpenApiDocumentTransformerContext
        {
            DocumentName = "v1",
            DescriptionGroups = [],
            ApplicationServices = services,
        };
        await new MotteJwtOpenApiSecurityScheme().TransformAsync(document, context, CancellationToken.None);
        return document;
    }
}
