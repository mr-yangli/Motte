using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Motte.DynamicProxy.Generators;

/// <summary>
/// Generates strongly typed interface proxies for interfaces marked with <c>[MotteProxy]</c>. Unsupported
/// interfaces or signatures produce compile diagnostics instead of falling back to runtime reflection.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class MotteProxyGenerator : IIncrementalGenerator
{
    private const string ProxyAttributeMetadataName = "Motte.DynamicProxy.MotteProxyAttribute";
    private const string TaskMetadataName = "System.Threading.Tasks.Task";
    private const string TaskOfTMetadataName = "System.Threading.Tasks.Task<TResult>";
    private const string ValueTaskMetadataName = "System.Threading.Tasks.ValueTask";
    private const string ValueTaskOfTMetadataName = "System.Threading.Tasks.ValueTask<TResult>";

    private static readonly SymbolDisplayFormat TypeFormat = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly DiagnosticDescriptor InvalidInterface = new(
        "MOTTEPROXY001",
        "Proxy interface is unsupported",
        "Interface '{0}' cannot generate a proxy: {1}",
        "Motte.DynamicProxy",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor InvalidMethod = new(
        "MOTTEPROXY002",
        "Proxy method is unsupported",
        "Method '{0}' on interface '{1}' cannot be proxied: {2}",
        "Motte.DynamicProxy",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>Registers the generator pipeline.</summary>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var interfaceTypes = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is InterfaceDeclarationSyntax { AttributeLists.Count: > 0 },
                static (syntaxContext, cancellationToken) =>
                    syntaxContext.SemanticModel.GetDeclaredSymbol(syntaxContext.Node, cancellationToken)
                    as INamedTypeSymbol)
            .Where(static symbol => symbol is not null)
            .Select(static (symbol, _) => symbol!);

        context.RegisterSourceOutput(
            interfaceTypes.Collect().Combine(context.CompilationProvider),
            static (productionContext, input) =>
                Generate(productionContext, input.Right, input.Left));
    }

    private static void Generate(
        SourceProductionContext context,
        Compilation compilation,
        ImmutableArray<INamedTypeSymbol> candidates)
    {
        var proxyAttribute = compilation.GetTypeByMetadataName(ProxyAttributeMetadataName);
        if (proxyAttribute is null)
        {
            return;
        }

        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var candidate in candidates)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (!seen.Add(candidate) || !HasProxyAttribute(candidate, proxyAttribute))
            {
                continue;
            }

            GenerateForInterface(context, candidate);
        }
    }

    private static bool HasProxyAttribute(INamedTypeSymbol symbol, INamedTypeSymbol proxyAttribute)
        => symbol.GetAttributes().Any(attribute =>
            SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, proxyAttribute));

    private static void GenerateForInterface(SourceProductionContext context, INamedTypeSymbol candidate)
    {
        var invalid = false;
        if (candidate.Arity != 0)
        {
            ReportInvalidInterface(context, candidate, GetSourceLocation(candidate), "generic interfaces are not supported");
            return;
        }

        if (candidate.ContainingType is not null)
        {
            ReportInvalidInterface(context, candidate, GetSourceLocation(candidate), "nested interfaces are not supported");
            return;
        }

        if (candidate.IsFileLocal)
        {
            ReportInvalidInterface(context, candidate, GetSourceLocation(candidate), "file-local interfaces are not supported");
            return;
        }

        if (candidate.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
        {
            ReportInvalidInterface(context, candidate, GetSourceLocation(candidate), "the interface must be public or internal");
            return;
        }

        var methods = new List<ProxyMethod>();
        var seenSignatures = new HashSet<string>(StringComparer.Ordinal);

        foreach (var declaringType in GetHierarchy(candidate))
        {
            foreach (var member in declaringType.GetMembers())
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (member is IPropertySymbol or IEventSymbol)
                {
                    ReportInvalidInterface(
                        context,
                        candidate,
                        GetSourceLocation(member),
                        $"member '{member.Name}' is not supported; proxies support methods only");
                    invalid = true;
                    continue;
                }

                if (member is not IMethodSymbol method)
                {
                    continue;
                }

                if (method.MethodKind != MethodKind.Ordinary)
                {
                    if (method.MethodKind is MethodKind.UserDefinedOperator or MethodKind.Conversion)
                    {
                        ReportInvalidInterface(
                            context,
                            candidate,
                            GetSourceLocation(member),
                            $"member '{member.Name}' is not supported; operators cannot be proxied");
                        invalid = true;
                    }

                    continue;
                }

                if (method.IsStatic)
                {
                    if (method.IsAbstract)
                    {
                        ReportInvalidMethod(context, candidate, method, "static interface methods are not supported");
                        invalid = true;
                    }

                    continue;
                }

                var signature = GetSignatureKey(method);
                if (!seenSignatures.Add(signature))
                {
                    continue;
                }

                if (!TryCreateProxyMethod(context, candidate, method, out var proxyMethod))
                {
                    invalid = true;
                    continue;
                }

                methods.Add(proxyMethod);
            }
        }

        if (invalid)
        {
            return;
        }

        EmitProxy(context, candidate, methods);
    }

    private static bool TryCreateProxyMethod(
        SourceProductionContext context,
        INamedTypeSymbol candidate,
        IMethodSymbol method,
        out ProxyMethod proxyMethod)
    {
        proxyMethod = default!;
        if (method.IsGenericMethod)
        {
            ReportInvalidMethod(context, candidate, method, "generic methods are not supported");
            return false;
        }

        if (method.ReturnsByRef || method.ReturnsByRefReadonly)
        {
            ReportInvalidMethod(context, candidate, method, "ref returns are not supported");
            return false;
        }

        if (IsUnsupportedType(method.ReturnType))
        {
            ReportInvalidMethod(context, candidate, method, "the return type cannot cross the proxy pipeline");
            return false;
        }

        foreach (var parameter in method.Parameters)
        {
            if (parameter.RefKind != RefKind.None)
            {
                ReportInvalidMethod(
                    context,
                    candidate,
                    method,
                    $"parameter '{parameter.Name}' uses a ref modifier, which is not supported");
                return false;
            }

            if (IsUnsupportedType(parameter.Type))
            {
                ReportInvalidMethod(
                    context,
                    candidate,
                    method,
                    $"parameter '{parameter.Name}' has a type that cannot cross the proxy pipeline");
                return false;
            }
        }

        var returnKind = GetReturnKind(method.ReturnType, out var resultType);
        proxyMethod = new ProxyMethod(method, returnKind, resultType);
        return true;
    }

    private static void EmitProxy(
        SourceProductionContext context,
        INamedTypeSymbol candidate,
        IReadOnlyList<ProxyMethod> methods)
    {
        var interfaceTypeName = candidate.ToDisplayString(TypeFormat);
        var namespaceName = candidate.ContainingNamespace.IsGlobalNamespace
            ? null
            : candidate.ContainingNamespace.ToDisplayString();
        var accessibility = candidate.DeclaredAccessibility == Accessibility.Public ? "public" : "internal";
        var factoryName = GetProxyFactoryName(candidate.Name);
        var source = new StringBuilder()
            .AppendLine("// <auto-generated />")
            .AppendLine("#pragma warning disable CS1591 // generated surface is documented by the marked interface")
            .AppendLine("#nullable enable");

        if (namespaceName is not null)
        {
            source.Append("namespace ")
                .Append(namespaceName)
                .AppendLine(";")
                .AppendLine();
        }

        source.Append(accessibility)
            .Append(" static class ")
            .Append(factoryName)
            .AppendLine()
            .AppendLine("{")
            .Append("    ")
            .Append(accessibility)
            .Append(" static ")
            .Append(interfaceTypeName)
            .AppendLine(" Create(")
            .Append("        ")
            .Append(interfaceTypeName)
            .AppendLine(" target,")
            .AppendLine("        global::System.IServiceProvider services,")
            .AppendLine("        params global::Motte.DynamicProxy.IMotteProxyInterceptor[] interceptors)")
            .AppendLine("    {")
            .AppendLine("        global::System.ArgumentNullException.ThrowIfNull(target);")
            .AppendLine("        global::System.ArgumentNullException.ThrowIfNull(services);")
            .AppendLine("        global::System.ArgumentNullException.ThrowIfNull(interceptors);")
            .AppendLine("        for (var interceptorIndex = 0; interceptorIndex < interceptors.Length; interceptorIndex++)")
            .AppendLine("        {")
            .AppendLine("            global::System.ArgumentNullException.ThrowIfNull(interceptors[interceptorIndex]);")
            .AppendLine("        }")
            .AppendLine("        return new Proxy(target, services, interceptors);")
            .AppendLine("    }")
            .AppendLine()
            .Append("    private sealed class Proxy : ")
            .AppendLine(interfaceTypeName)
            .AppendLine("    {")
            .Append("        private readonly ")
            .Append(interfaceTypeName)
            .AppendLine(" _target;")
            .AppendLine("        private readonly global::System.IServiceProvider _services;")
            .AppendLine("        private readonly global::Motte.DynamicProxy.IMotteProxyInterceptor[] _interceptors;")
            .AppendLine()
            .Append("        internal Proxy(")
            .Append(interfaceTypeName)
            .AppendLine(" target,")
            .AppendLine("            global::System.IServiceProvider services,")
            .AppendLine("            global::Motte.DynamicProxy.IMotteProxyInterceptor[] interceptors)")
            .AppendLine("        {")
            .AppendLine("            _target = target;")
            .AppendLine("            _services = services;")
            .AppendLine("            _interceptors = (global::Motte.DynamicProxy.IMotteProxyInterceptor[])interceptors.Clone();")
            .AppendLine("        }");

        foreach (var method in methods)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            AppendMethod(source, interfaceTypeName, method);
        }

        source.AppendLine("    }")
            .AppendLine("}");

        var hintName = "MotteProxy_" + SanitizeHintName(candidate.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)) + ".g.cs";
        context.AddSource(hintName, SourceText.From(source.ToString(), Encoding.UTF8));
    }

    private static void AppendMethod(StringBuilder source, string interfaceTypeName, ProxyMethod proxyMethod)
    {
        var method = proxyMethod.Symbol;
        var occupied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in method.Parameters)
        {
            occupied.Add(parameter.Name);
        }

        var argumentsName = GetUniqueIdentifier("motteArguments", occupied);
        var resultName = GetUniqueIdentifier("motteResult", occupied);
        var targetName = GetUniqueIdentifier("motteTarget", occupied);
        var lambdaArgumentsName = GetUniqueIdentifier("motteLambdaArguments", occupied);
        var isAsync = proxyMethod.ReturnKind is ReturnKind.Task
            or ReturnKind.TaskOfT
            or ReturnKind.ValueTask
            or ReturnKind.ValueTaskOfT;

        source.Append("        public ");
        if (isAsync)
        {
            source.Append("async ");
        }

        source.Append(method.ReturnType.ToDisplayString(TypeFormat))
            .Append(' ')
            .Append(EscapeIdentifier(method.Name))
            .Append('(');
        AppendParameters(source, method);
        source.AppendLine(")")
            .AppendLine("        {")
            .Append("            var ")
            .Append(argumentsName)
            .Append(" = new object?[] { ")
            .Append(string.Join(", ", method.Parameters.Select(static parameter => EscapeIdentifier(parameter.Name))))
            .AppendLine(" };");

        var targetCall = targetName + "." + EscapeIdentifier(method.Name) + "("
            + string.Join(
                ", ",
                method.Parameters.Select((parameter, index) =>
                    "(" + parameter.Type.ToDisplayString(TypeFormat) + ")" + lambdaArgumentsName + "[" + index + "]!"))
            + ")";
        var lambdaPrefix = "static (" + interfaceTypeName + " " + targetName + ", object?[] " + lambdaArgumentsName + ") => ";
        var lambda = proxyMethod.ReturnKind switch
        {
            ReturnKind.Void => lambdaPrefix + "{ " + targetCall + "; return global::Motte.DynamicProxy.MotteProxyPipeline.FromResult(null); }",
            ReturnKind.Sync => lambdaPrefix + "global::Motte.DynamicProxy.MotteProxyPipeline.FromResult(" + targetCall + ")",
            ReturnKind.Task or ReturnKind.ValueTask => lambdaPrefix + "global::Motte.DynamicProxy.MotteProxyPipeline.AwaitAsync(" + targetCall + ")",
            ReturnKind.TaskOfT or ReturnKind.ValueTaskOfT => lambdaPrefix + "global::Motte.DynamicProxy.MotteProxyPipeline.BoxAsync(" + targetCall + ")",
            _ => throw new InvalidOperationException("Unknown return kind."),
        };
        var pipelineCall = "global::Motte.DynamicProxy.MotteProxyPipeline.InvokeAsync("
            + "this._target, typeof(" + interfaceTypeName + "), "
            + SymbolDisplay.FormatLiteral(method.Name, quote: true) + ", "
            + argumentsName + ", this._services, this._interceptors, " + lambda + ")";

        if (isAsync)
        {
            if (proxyMethod.ReturnKind is ReturnKind.TaskOfT or ReturnKind.ValueTaskOfT)
            {
                source.Append("            var ")
                    .Append(resultName)
                    .Append(" = await ")
                    .Append(pipelineCall)
                    .AppendLine(";")
                    .Append("            return (")
                    .Append(proxyMethod.ResultType!.ToDisplayString(TypeFormat))
                    .Append(')')
                    .Append(resultName)
                    .AppendLine("!;");
            }
            else
            {
                source.Append("            await ")
                    .Append(pipelineCall)
                    .AppendLine(";");
            }
        }
        else if (proxyMethod.ReturnKind == ReturnKind.Void)
        {
            source.Append("            ")
                .Append(pipelineCall)
                .AppendLine(".GetAwaiter().GetResult();");
        }
        else
        {
            source.Append("            var ")
                .Append(resultName)
                .Append(" = ")
                .Append(pipelineCall)
                .AppendLine(".GetAwaiter().GetResult();")
                .Append("            return (")
                .Append(proxyMethod.ResultType!.ToDisplayString(TypeFormat))
                .Append(')')
                .Append(resultName)
                .AppendLine("!;");
        }

        source.AppendLine("        }");
    }

    private static void AppendParameters(StringBuilder source, IMethodSymbol method)
    {
        for (var index = 0; index < method.Parameters.Length; index++)
        {
            if (index > 0)
            {
                source.Append(", ");
            }

            var parameter = method.Parameters[index];
            source.Append(parameter.Type.ToDisplayString(TypeFormat))
                .Append(' ')
                .Append(EscapeIdentifier(parameter.Name));
        }
    }

    private static IEnumerable<INamedTypeSymbol> GetHierarchy(INamedTypeSymbol symbol)
    {
        yield return symbol;
        foreach (var contract in symbol.AllInterfaces)
        {
            yield return contract;
        }
    }

    private static string GetSignatureKey(IMethodSymbol method)
    {
        var builder = new StringBuilder(method.Name).Append('(');
        foreach (var parameter in method.Parameters)
        {
            builder.Append(parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).Append(',');
        }

        return builder.Append(')').ToString();
    }

    private static bool IsUnsupportedType(ITypeSymbol type)
    {
        if (type.TypeKind is TypeKind.Error or TypeKind.Pointer or TypeKind.FunctionPointer)
        {
            return true;
        }

        if (type.IsRefLikeType || type is ITypeParameterSymbol)
        {
            return true;
        }

        if (type is IArrayTypeSymbol array)
        {
            return IsUnsupportedType(array.ElementType);
        }

        if (type is INamedTypeSymbol named)
        {
            foreach (var argument in named.TypeArguments)
            {
                if (IsUnsupportedType(argument))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ReturnKind GetReturnKind(ITypeSymbol returnType, out ITypeSymbol? resultType)
    {
        resultType = null;
        if (returnType.SpecialType == SpecialType.System_Void)
        {
            return ReturnKind.Void;
        }

        if (returnType is INamedTypeSymbol named)
        {
            var original = named.OriginalDefinition.ToDisplayString();
            if (original == TaskMetadataName && !named.IsGenericType)
            {
                return ReturnKind.Task;
            }

            if (original == ValueTaskMetadataName && !named.IsGenericType)
            {
                return ReturnKind.ValueTask;
            }

            if (original == TaskOfTMetadataName)
            {
                resultType = named.TypeArguments[0];
                return ReturnKind.TaskOfT;
            }

            if (original == ValueTaskOfTMetadataName)
            {
                resultType = named.TypeArguments[0];
                return ReturnKind.ValueTaskOfT;
            }
        }

        resultType = returnType;
        return ReturnKind.Sync;
    }

    private static void ReportInvalidInterface(
        SourceProductionContext context,
        INamedTypeSymbol candidate,
        Location? location,
        string reason)
    {
        context.ReportDiagnostic(Diagnostic.Create(
            InvalidInterface,
            location ?? GetSourceLocation(candidate),
            candidate.ToDisplayString(),
            reason));
    }

    private static void ReportInvalidMethod(
        SourceProductionContext context,
        INamedTypeSymbol candidate,
        IMethodSymbol method,
        string reason)
    {
        context.ReportDiagnostic(Diagnostic.Create(
            InvalidMethod,
            GetSourceLocation(method) ?? GetSourceLocation(candidate),
            method.Name,
            candidate.ToDisplayString(),
            reason));
    }

    private static Location? GetSourceLocation(ISymbol symbol)
        => symbol.Locations.FirstOrDefault(static location => location.IsInSource);

    private static string GetProxyFactoryName(string interfaceName)
    {
        var name = interfaceName;
        if (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]))
        {
            name = name.Substring(1);
        }

        return EscapeIdentifier(name + "Proxy");
    }

    private static string SanitizeHintName(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (character <= 0x7f && char.IsLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else
            {
                builder.Append('_')
                    .Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
            }
        }

        return builder.ToString();
    }

    private static string GetUniqueIdentifier(string preferred, HashSet<string> occupiedIdentifiers)
    {
        var identifier = preferred;
        var suffix = 0;
        while (!occupiedIdentifiers.Add(identifier))
        {
            suffix++;
            identifier = preferred + "_" + suffix;
        }

        return identifier;
    }

    private static string EscapeIdentifier(string identifier)
        => SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None
            || SyntaxFacts.GetContextualKeywordKind(identifier) != SyntaxKind.None
            ? "@" + identifier
            : identifier;

    private enum ReturnKind
    {
        Void,
        Sync,
        Task,
        TaskOfT,
        ValueTask,
        ValueTaskOfT,
    }

    private sealed class ProxyMethod(
        IMethodSymbol symbol,
        ReturnKind returnKind,
        ITypeSymbol? resultType)
    {
        public IMethodSymbol Symbol { get; } = symbol;

        public ReturnKind ReturnKind { get; } = returnKind;

        public ITypeSymbol? ResultType { get; } = resultType;
    }
}
