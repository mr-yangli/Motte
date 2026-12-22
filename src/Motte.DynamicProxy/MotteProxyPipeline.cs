namespace Motte.DynamicProxy;

/// <summary>
/// Executes the interceptor chain around a compile-time generated proxy call.
/// </summary>
public static class MotteProxyPipeline
{
    /// <summary>
    /// Runs the registered interceptors in order around a target call.
    /// </summary>
    /// <typeparam name="TTarget">Target implementation type.</typeparam>
    /// <param name="target">Target implementation wrapped by the proxy.</param>
    /// <param name="targetType">Interface whose proxy received the call.</param>
    /// <param name="methodName">Name of the invoked interface method.</param>
    /// <param name="arguments">Arguments in declaration order.</param>
    /// <param name="services">Service provider supplied when the proxy was created.</param>
    /// <param name="interceptors">Interceptors ordered from outermost to innermost.</param>
    /// <param name="invokeTarget">Strongly typed target invocation emitted by the generator.</param>
    /// <returns>The target result, boxed when the method returns a value.</returns>
    public static async ValueTask<object?> InvokeAsync<TTarget>(
        TTarget target,
        Type targetType,
        string methodName,
        object?[] arguments,
        IServiceProvider services,
        IReadOnlyList<IMotteProxyInterceptor> interceptors,
        Func<TTarget, object?[], ValueTask<object?>> invokeTarget)
        where TTarget : class
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(targetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(interceptors);
        ArgumentNullException.ThrowIfNull(invokeTarget);

        if (interceptors.Count == 0)
        {
            return await invokeTarget(target, arguments);
        }

        var invocation = new MotteProxyInvocation(targetType, methodName, arguments, services);
        Func<ValueTask<object?>> next = () => invokeTarget(target, arguments);
        for (var index = interceptors.Count - 1; index >= 0; index--)
        {
            var interceptor = interceptors[index];
            var capturedNext = next;
            next = () => interceptor.InvokeAsync(invocation, capturedNext);
        }

        return await next();
    }

    /// <summary>Adapts a <see cref="ValueTask{TResult}"/> into the pipeline's boxed result shape.</summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="task">Task to await.</param>
    /// <returns>The awaited result.</returns>
    public static async ValueTask<object?> BoxAsync<T>(ValueTask<T> task) => await task;

    /// <summary>Adapts a <see cref="Task{TResult}"/> into the pipeline's boxed result shape.</summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="task">Task to await.</param>
    /// <returns>The awaited result.</returns>
    public static async ValueTask<object?> BoxAsync<T>(Task<T> task) => await task;

    /// <summary>Adapts a non-generic <see cref="ValueTask"/> into the pipeline's result shape.</summary>
    /// <param name="task">Task to await.</param>
    /// <returns><see langword="null"/> once the task completes.</returns>
    public static async ValueTask<object?> AwaitAsync(ValueTask task)
    {
        await task;
        return null;
    }

    /// <summary>Adapts a non-generic <see cref="Task"/> into the pipeline's result shape.</summary>
    /// <param name="task">Task to await.</param>
    /// <returns><see langword="null"/> once the task completes.</returns>
    public static async ValueTask<object?> AwaitAsync(Task task)
    {
        await task;
        return null;
    }

    /// <summary>Wraps a synchronous result for the pipeline.</summary>
    /// <param name="value">Value returned by a synchronous target method.</param>
    /// <returns>A completed pipeline result.</returns>
    public static ValueTask<object?> FromResult(object? value) => ValueTask.FromResult(value);
}
