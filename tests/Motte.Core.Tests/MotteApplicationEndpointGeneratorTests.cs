using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Motte.Generators.HttpApi;
using Xunit;

namespace Motte.Core.Tests;

public sealed class MotteApplicationEndpointGeneratorTests
{
    [Fact]
    public void Generator_ReportsDuplicateHttpRoutes()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Motte.AspNetCore.HttpApi
            {
                public interface IApplicationService { }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRouteAttribute(string method, string template) : Attribute
                {
                    public string Method { get; } = method;
                    public string Template { get; } = template;
                }
            }

            namespace Microsoft.AspNetCore.Mvc
            {
                [AttributeUsage(AttributeTargets.Parameter)]
                public sealed class FromRouteAttribute : Attribute
                {
                    public string? Name { get; set; }
                }
                [AttributeUsage(AttributeTargets.Parameter)]
                public sealed class FromQueryAttribute : Attribute
                {
                    public string? Name { get; set; }
                }
                [AttributeUsage(AttributeTargets.Parameter)]
                public sealed class FromBodyAttribute : Attribute { }
                [AttributeUsage(AttributeTargets.Parameter)]
                public sealed class FromServicesAttribute : Attribute { }
            }

            namespace Microsoft.AspNetCore.Authorization
            {
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class AuthorizeAttribute : Attribute
                {
                    public string? Policy { get; set; }
                    public string? Roles { get; set; }
                    public string? AuthenticationSchemes { get; set; }
                }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class AllowAnonymousAttribute : Attribute { }
            }

            namespace Demo
            {
                public interface IFirstService : Motte.AspNetCore.HttpApi.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("GET", "/items/{id}")]
                    System.Threading.Tasks.Task<string> GetAsync(
                        [Microsoft.AspNetCore.Mvc.FromRoute] int id,
                        CancellationToken cancellationToken);
                }

                public interface ISecondService : Motte.AspNetCore.HttpApi.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("get", "/items/{id}")]
                    System.Threading.Tasks.Task<string> GetAsync(
                        [Microsoft.AspNetCore.Mvc.FromRoute] int id,
                        CancellationToken cancellationToken);
                }
            }
            """;

        var diagnostics = RunGenerator(source).GetRunResult().Diagnostics
            .Where(item => item.Id == "MOTTEAPI002")
            .ToArray();

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
    }

    [Fact]
    public void Generator_ReportsParametersWithoutExplicitBinding()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Motte.AspNetCore.HttpApi
            {
                public interface IApplicationService { }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRouteAttribute(string method, string template) : Attribute
                {
                    public string Method { get; } = method;
                    public string Template { get; } = template;
                }
            }

            namespace Demo
            {
                public interface IUserService : Motte.AspNetCore.HttpApi.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("POST", "/users")]
                    System.Threading.Tasks.Task<string> CreateAsync(
                        string name,
                        CancellationToken cancellationToken);
                }
            }
            """;

        var diagnostic = Assert.Single(
            RunGenerator(source).GetRunResult().Diagnostics,
            item => item.Id == "MOTTEAPI003");

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [Fact]
    public void Generator_ReportsRoutesWithoutServiceMarkerAndRawHttpResults()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Motte.AspNetCore.HttpApi
            {
                public interface IApplicationService { }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRouteAttribute(string method, string template) : Attribute
                {
                    public string Method { get; } = method;
                    public string Template { get; } = template;
                }
            }

            namespace Microsoft.AspNetCore.Http
            {
                public interface IResult { }
            }

            namespace Demo
            {
                public interface IUnmarkedService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("GET", "/unmarked")]
                    Task<string> GetAsync(CancellationToken cancellationToken);
                }

                public interface IRawResultService : Motte.AspNetCore.HttpApi.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("GET", "/raw")]
                    Task<Microsoft.AspNetCore.Http.IResult> GetAsync(CancellationToken cancellationToken);
                }
            }
            """;

        var diagnostics = RunGenerator(source).GetRunResult().Diagnostics
            .Where(item => item.Id == "MOTTEAPI001")
            .ToArray();

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
    }

    [Fact]
    public void Generator_UsesUniqueIdentifiersWhenParametersMatchGeneratedNames()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Motte.AspNetCore.HttpApi
            {
                public interface IApplicationService { }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRouteAttribute(string method, string template) : Attribute
                {
                    public string Method { get; } = method;
                    public string Template { get; } = template;
                }
            }

            namespace Microsoft.AspNetCore.Mvc
            {
                [AttributeUsage(AttributeTargets.Parameter)]
                public sealed class FromQueryAttribute : Attribute
                {
                    public string? Name { get; set; }
                }
            }

            namespace Demo
            {
                public interface ICollisionService : Motte.AspNetCore.HttpApi.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("GET", "/collision")]
                    Task<int> GetAsync(
                        [Microsoft.AspNetCore.Mvc.FromQuery] int motteEndpoint0,
                        [Microsoft.AspNetCore.Mvc.FromQuery] int motteHttpContext0,
                        [Microsoft.AspNetCore.Mvc.FromQuery] int motteService0,
                        [Microsoft.AspNetCore.Mvc.FromQuery] int motteValue0,
                        [Microsoft.AspNetCore.Mvc.FromQuery] int motteResult0,
                        CancellationToken __motteEndpoints);
                }
            }
            """;

        var generatedSource = RunGenerator(source)
            .GetRunResult()
            .Results
            .Single()
            .GeneratedSources
            .Single()
            .SourceText
            .ToString();

        Assert.Contains("IEndpointRouteBuilder __motteEndpoints_1", generatedSource);
        Assert.Contains("var motteEndpoint0_1 = __motteEndpoints_1.MapMethods", generatedSource);
        Assert.Contains("HttpContext motteHttpContext0_1", generatedSource);
        Assert.Contains("var motteService0_1 =", generatedSource);
        Assert.Contains("var motteValue0_1 =", generatedSource);
    }

    [Fact]
    public void Generator_AddsRateLimitAndIdempotencyEndpointMetadata()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Motte.AspNetCore.HttpApi
            {
                public interface IApplicationService { }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRouteAttribute(string method, string template) : Attribute
                {
                    public string Method { get; } = method;
                    public string Template { get; } = template;
                }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRateLimitAttribute(string policyName) : Attribute
                {
                    public string PolicyName { get; } = policyName;
                }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteIdempotentAttribute : Attribute { }
            }

            namespace Microsoft.AspNetCore.Mvc
            {
                [AttributeUsage(AttributeTargets.Parameter)]
                public sealed class FromBodyAttribute : Attribute { }
            }

            namespace Demo
            {
                public sealed class Request { }
                public interface IWriteService : Motte.AspNetCore.HttpApi.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("POST", "/writes")]
                    [Motte.AspNetCore.HttpApi.MotteRateLimit("writes")]
                    [Motte.AspNetCore.HttpApi.MotteIdempotent]
                    Task<string> CreateAsync(
                        [Microsoft.AspNetCore.Mvc.FromBody] Request request,
                        CancellationToken cancellationToken);
                }
            }
            """;

        var result = RunGenerator(source).GetRunResult();
        Assert.Empty(result.Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var generatedSource = Assert.Single(result.Results.Single().GeneratedSources)
            .SourceText.ToString();

        Assert.Contains(".RequireRateLimiting(\"writes\");", generatedSource);
        Assert.Contains(
            ".WithMetadata(new global::Motte.AspNetCore.HttpApi.MotteIdempotentAttribute());",
            generatedSource);
        Assert.Contains(
            ".Produces<global::Motte.AspNetCore.Http.MotteApiEnvelope<object?>>(global::Microsoft.AspNetCore.Http.StatusCodes.Status429TooManyRequests);",
            generatedSource);
        Assert.Contains(
            ".Produces<global::Motte.AspNetCore.Http.MotteApiEnvelope<object?>>(global::Microsoft.AspNetCore.Http.StatusCodes.Status503ServiceUnavailable);",
            generatedSource);
    }

    [Fact]
    public void Generator_ForwardsDisableAuditingOntoTheEndpointItGenerates()
    {
        // The audit middleware decides from endpoint metadata alone. A service that marked itself out of the
        // audit trail would keep being captured — parameters and response body included — if the generator
        // did not carry the declaration across.
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Motte.AspNetCore.HttpApi
            {
                public interface IApplicationService { }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRouteAttribute(string method, string template) : Attribute
                {
                    public string Method { get; } = method;
                    public string Template { get; } = template;
                }
            }

            namespace Motte.AuditLogging
            {
                [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Method)]
                public sealed class DisableMotteAuditingAttribute : Attribute { }
            }

            namespace Microsoft.AspNetCore.Mvc
            {
                [AttributeUsage(AttributeTargets.Parameter)]
                public sealed class FromBodyAttribute : Attribute { }
            }

            namespace Demo
            {
                public sealed class Request { }
                public interface IWriteService : Motte.AspNetCore.HttpApi.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("POST", "/writes")]
                    [Motte.AuditLogging.DisableMotteAuditing]
                    Task<string> CreateAsync(
                        [Microsoft.AspNetCore.Mvc.FromBody] Request request,
                        CancellationToken cancellationToken);
                }
            }
            """;

        var result = RunGenerator(source).GetRunResult();
        Assert.Empty(result.Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        var generatedSource = Assert.Single(result.Results.Single().GeneratedSources)
            .SourceText.ToString();

        Assert.Contains(
            ".WithMetadata(new global::Motte.AuditLogging.DisableMotteAuditingAttribute());",
            generatedSource);
    }

    [Fact]
    public void Generator_ReportsEmptyRateLimitPolicyName()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Motte.AspNetCore.HttpApi
            {
                public interface IApplicationService { }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRouteAttribute(string method, string template) : Attribute
                {
                    public string Method { get; } = method;
                    public string Template { get; } = template;
                }
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRateLimitAttribute(string policyName) : Attribute { }
            }

            namespace Demo
            {
                public interface IWriteService : Motte.AspNetCore.HttpApi.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("GET", "/writes")]
                    [Motte.AspNetCore.HttpApi.MotteRateLimit("")]
                    Task<string> GetAsync(CancellationToken cancellationToken);
                }
            }
            """;

        var diagnostic = Assert.Single(
            RunGenerator(source).GetRunResult().Diagnostics,
            static item => item.Id == "MOTTEAPI005");

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [Fact]
    public void Generator_AcceptsDddApplicationServiceMarker()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Motte.Application.Services
            {
                public interface IApplicationService { }
            }

            namespace Motte.AspNetCore.HttpApi
            {
                [AttributeUsage(AttributeTargets.Method)]
                public sealed class MotteRouteAttribute(string method, string template) : Attribute
                {
                    public string Method { get; } = method;
                    public string Template { get; } = template;
                }
            }

            namespace Demo
            {
                public interface IItemsService : Motte.Application.Services.IApplicationService
                {
                    [Motte.AspNetCore.HttpApi.MotteRoute("GET", "/items")]
                    Task<string> GetAsync(CancellationToken cancellationToken);
                }
            }
            """;

        var run = RunGenerator(source).GetRunResult();

        Assert.DoesNotContain(run.Diagnostics, static item => item.Severity == DiagnosticSeverity.Error);
        var generated = Assert.Single(run.GeneratedTrees).ToString();
        Assert.Contains("/items", generated, StringComparison.Ordinal);
        Assert.Contains("IItemsService", generated, StringComparison.Ordinal);
    }

    [Fact]
    public void Generator_EmitsReferencedApplicationContractsInHttpApiAssembly()
    {
        const string contractsSource = """
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using Motte.AspNetCore.HttpApi;

            namespace Demo
            {
                public interface IDemoService : IApplicationService
                {
                    [MotteRoute("GET", "/demo/{id}")]
                    Task<string> GetAsync([FromRoute] int id, CancellationToken cancellationToken);
                }
            }
            """;

        var contractsCompilation = CreateCompilation("Demo.Application.Contracts", contractsSource);
        var contractsGeneration = RunGenerator(contractsCompilation).GetRunResult();
        Assert.DoesNotContain(contractsGeneration.Results, static result => result.GeneratedSources.Length > 0);

        using var stream = new MemoryStream();
        var emit = contractsCompilation.Emit(stream);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        stream.Position = 0;
        var contractsReference = MetadataReference.CreateFromStream(stream);
        var httpApiCompilation = CreateCompilation(
            "Demo.HttpApi",
            "// The HTTP API assembly owns endpoint generation for its application contracts.",
            contractsReference);
        Assert.NotNull(httpApiCompilation.GetTypeByMetadataName("Demo.IDemoService"));
        Assert.NotNull(httpApiCompilation.GetTypeByMetadataName("Motte.AspNetCore.HttpApi.MotteRouteAttribute"));
        var generated = RunGenerator(httpApiCompilation).GetRunResult();

        Assert.DoesNotContain(generated.Diagnostics, static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var source = Assert.Single(Assert.Single(generated.Results).GeneratedSources).SourceText.ToString();
        Assert.Contains("MapDemoApplicationContractsApplicationEndpoints", source);
        Assert.Contains("global::Demo.IDemoService", source);
        Assert.Contains("/demo/{id}", source);
    }

    [Fact]
    public void Generator_ReportsHttpApiAssemblyWithoutReferencedApplicationContracts()
    {
        var compilation = CreateCompilation(
            "Demo.HttpApi",
            "// The HTTP API assembly forgot to reference Demo.Application.Contracts.");

        var result = RunGenerator(compilation).GetRunResult();

        var diagnostic = Assert.Single(result.Diagnostics, static item => item.Id == "MOTTEAPI008");
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("Demo.HttpApi", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Demo.Application.Contracts", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    private static GeneratorDriver RunGenerator(string source)
        => RunGenerator(CreateCompilation("MotteApplicationEndpointGeneratorTests", source));

    private static CSharpCompilation CreateCompilation(
        string assemblyName,
        string source,
        params MetadataReference[] additionalReferences)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Concat(additionalReferences);
        return CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(
                source,
                new CSharpParseOptions(LanguageVersion.Preview))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static GeneratorDriver RunGenerator(Compilation compilation)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new MotteApplicationEndpointGenerator().AsSourceGenerator()],
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview));

        return driver.RunGeneratorsAndUpdateCompilation(
            compilation,
            out _,
            out _);
    }
}
