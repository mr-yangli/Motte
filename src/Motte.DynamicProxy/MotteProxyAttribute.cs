namespace Motte.DynamicProxy;

/// <summary>
/// Marks an interface for compile-time proxy generation.
/// </summary>
/// <remarks>
/// <para>
/// The generator emits a factory named <c>{InterfaceNameWithoutLeadingI}Proxy</c> in the interface's
/// namespace. Its <c>Create(target, services, interceptors)</c> method returns a strongly typed proxy that
/// runs the interceptors in registration order and then forwards to <c>target</c>. Unsupported interfaces or
/// method signatures produce compile diagnostics instead of falling back to runtime reflection.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Interface, AllowMultiple = false, Inherited = false)]
public sealed class MotteProxyAttribute
    : Attribute
;
