namespace Motte.DynamicProxy;

/// <summary>
/// Describes one proxied interface call without exposing runtime reflection metadata.
/// </summary>
public sealed class MotteProxyInvocation
{
    /// <summary>Creates an invocation descriptor.</summary>
    /// <param name="targetType">Interface whose proxy received the call.</param>
    /// <param name="methodName">Name of the interface method being invoked.</param>
    /// <param name="arguments">Arguments passed to the method in declaration order.</param>
    /// <param name="services">Service provider supplied when the proxy was created.</param>
    public MotteProxyInvocation(Type targetType, string methodName, object?[] arguments, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(services);
        TargetType = targetType;
        MethodName = methodName;
        Arguments = arguments;
        Services = services;
    }

    /// <summary>Interface whose method was called.</summary>
    public Type TargetType { get; }

    /// <summary>Name of the method being invoked.</summary>
    public string MethodName { get; }

    /// <summary>Arguments passed to the method in declaration order.</summary>
    public IReadOnlyList<object?> Arguments { get; }

    /// <summary>Service provider supplied when the proxy was created.</summary>
    public IServiceProvider Services { get; }
}
