namespace Motte.DynamicProxy;

/// <summary>
/// Intercepts calls routed through a compile-time generated Motte proxy.
/// </summary>
public interface IMotteProxyInterceptor
{
    /// <summary>
    /// Runs around the target call; invoke <paramref name="next"/> exactly once to continue the pipeline.
    /// </summary>
    /// <param name="invocation">Description of the current call.</param>
    /// <param name="next">Continues to the next interceptor, or to the target when this is the last one.</param>
    /// <returns>The call result boxed for the generated proxy to convert back to the method's return type.</returns>
    ValueTask<object?> InvokeAsync(MotteProxyInvocation invocation, Func<ValueTask<object?>> next);
}
