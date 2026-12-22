using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Motte.DynamicProxy.Generators;
using Xunit;

namespace Motte.Core.Tests;

public sealed class MotteProxyGeneratorTests
{
    [Fact]
    public void Generator_ReportsUnsupportedSignaturesAndMembers()
    {
        const string source = """
            using System.Threading.Tasks;
            using Motte.DynamicProxy;

            namespace Demo
            {
                [MotteProxy]
                public interface IUnsupported
                {
                    void TakesRef(ref int value);
                    T Generic<T>(T value);
                    ref int RefReturn();
                    int Property { get; }
                }
            }
            """;

        var run = RunGenerator(source);

        var methodDiagnostics = run.GetRunResult().Diagnostics
            .Where(item => item.Id == "MOTTEPROXY002")
            .ToArray();
        Assert.Equal(3, methodDiagnostics.Length);
        Assert.All(methodDiagnostics, diagnostic =>
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));

        var interfaceDiagnostic = Assert.Single(
            run.GetRunResult().Diagnostics,
            item => item.Id == "MOTTEPROXY001");
        Assert.Equal(DiagnosticSeverity.Error, interfaceDiagnostic.Severity);
    }

    [Fact]
    public void Generator_ReportsGenericAndNestedInterfaces()
    {
        const string source = """
            using Motte.DynamicProxy;

            namespace Demo
            {
                [MotteProxy]
                public interface IGeneric<T>
                {
                    void Run();
                }

                public static class Container
                {
                    [MotteProxy]
                    public interface INested
                    {
                        void Run();
                    }
                }
            }
            """;

        var diagnostics = RunGenerator(source).GetRunResult().Diagnostics
            .Where(item => item.Id == "MOTTEPROXY001")
            .ToArray();

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity));
    }

    [Fact]
    public void Generator_EmitsCompilableProxyForSupportedSignatures()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Motte.DynamicProxy;

            namespace Demo
            {
                public sealed record Reply(string Value);

                [MotteProxy]
                public interface ISampleService
                {
                    Task RunAsync(int value, CancellationToken cancellationToken);
                    Task<string?> EchoAsync(string? value);
                    ValueTask<Reply?> FindAsync(long id);
                    ValueTask RemoveAsync(Guid id);
                    void Reset();
                    int Count();
                }
            }
            """;

        var run = RunGenerator(source, out var outputCompilation);

        Assert.Empty(run.GetRunResult().Diagnostics);
        var generatedSource = Assert.Single(run.GetRunResult().Results.Single().GeneratedSources)
            .SourceText
            .ToString();

        Assert.Contains("public static class SampleServiceProxy", generatedSource, StringComparison.Ordinal);
        Assert.Contains("public static global::Demo.ISampleService Create(", generatedSource, StringComparison.Ordinal);
        Assert.Contains("Task RunAsync(", generatedSource, StringComparison.Ordinal);
        Assert.Contains("Task<string?> EchoAsync(", generatedSource, StringComparison.Ordinal);
        Assert.Contains("ValueTask<global::Demo.Reply?> FindAsync(", generatedSource, StringComparison.Ordinal);
        Assert.Contains("void Reset(", generatedSource, StringComparison.Ordinal);
        Assert.Contains("int Count(", generatedSource, StringComparison.Ordinal);
        Assert.DoesNotContain("DispatchProxy", generatedSource, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Reflection", generatedSource, StringComparison.Ordinal);
        Assert.Empty(outputCompilation.GetDiagnostics()
            .Where(item => item.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Generator_UsesUniqueIdentifiersWhenParametersMatchGeneratedNames()
    {
        const string source = """
            using System.Threading.Tasks;
            using Motte.DynamicProxy;

            namespace Demo
            {
                [MotteProxy]
                public interface ICollisionService
                {
                    Task<string> CollideAsync(
                        string motteArguments,
                        int motteResult,
                        string motteTarget,
                        string motteLambdaArguments,
                        string _target,
                        string _services,
                        string _interceptors);
                }
            }
            """;

        var run = RunGenerator(source, out var outputCompilation);

        Assert.Empty(run.GetRunResult().Diagnostics);
        Assert.Empty(outputCompilation.GetDiagnostics()
            .Where(item => item.Severity == DiagnosticSeverity.Error));
        var generatedSource = Assert.Single(run.GetRunResult().Results.Single().GeneratedSources)
            .SourceText
            .ToString();
        Assert.Contains("this._target, typeof(global::Demo.ICollisionService)", generatedSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Generator_EmitsUniqueHintNamesForNamespacesThatSanitizeAlike()
    {
        const string source = """
            using Motte.DynamicProxy;

            namespace Demo.A_B
            {
                [MotteProxy]
                public interface IService
                {
                    void Run();
                }
            }

            namespace Demo_A.B
            {
                [MotteProxy]
                public interface IService
                {
                    void Run();
                }
            }
            """;

        var run = RunGenerator(source, out var outputCompilation);

        Assert.Empty(run.GetRunResult().Diagnostics);
        Assert.Equal(
            2,
            run.GetRunResult().Results.Single().GeneratedSources.Length);
        Assert.Empty(outputCompilation.GetDiagnostics()
            .Where(item => item.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Generator_EmitsInheritedMethodsAndTuples()
    {
        const string source = """
            using System.Threading.Tasks;
            using Motte.DynamicProxy;

            namespace Demo
            {
                public interface IBaseService
                {
                    Task<int> CountAsync(int value);
                }

                [MotteProxy]
                public interface IDerivedService : IBaseService
                {
                    (int Total, string Name) Format((int Id, string Label) input);
                }
            }
            """;

        var run = RunGenerator(source, out var outputCompilation);

        Assert.Empty(run.GetRunResult().Diagnostics);
        Assert.Empty(outputCompilation.GetDiagnostics()
            .Where(item => item.Severity == DiagnosticSeverity.Error));
        var generatedSource = Assert.Single(run.GetRunResult().Results.Single().GeneratedSources)
            .SourceText
            .ToString();
        Assert.Contains("Task<int> CountAsync(", generatedSource, StringComparison.Ordinal);
        Assert.Contains("Create(", generatedSource, StringComparison.Ordinal);
    }

    private static GeneratorDriver RunGenerator(string source)
        => RunGenerator(source, out _);

    private static GeneratorDriver RunGenerator(string source, out Compilation outputCompilation)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Concat([MetadataReference.CreateFromFile(typeof(Motte.DynamicProxy.MotteProxyAttribute).Assembly.Location)]);
        var compilation = CSharpCompilation.Create(
            "MotteProxyGeneratorTests",
            [CSharpSyntaxTree.ParseText(
                source,
                new CSharpParseOptions(LanguageVersion.Preview))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new MotteProxyGenerator().AsSourceGenerator()],
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview));

        return driver.RunGeneratorsAndUpdateCompilation(
            compilation,
            out outputCompilation,
            out _);
    }
}
