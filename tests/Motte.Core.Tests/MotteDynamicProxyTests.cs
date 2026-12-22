using System.Threading;
using System.Threading.Tasks;
using Motte.AspNetCore.Http;
using Motte.Authentication.Jwt;
using Motte.DynamicProxy;
using Xunit;

namespace Motte.Core.Tests;

public sealed class MotteDynamicProxyTests
{
    [Fact]
    public async Task GeneratedAuthProxy_InterceptsValueTaskCallAndArguments()
    {
        var target = new StubAuthService();
        var interceptor = new RecordingInterceptor();
        var proxy = MotteAuthApplicationServiceProxy.Create(
            target,
            EmptyServiceProvider.Instance,
            interceptor);
        var request = new MotteLoginRequest { UserName = "ada", Password = "secret" };

        var result = await proxy.LoginAsync(request, CancellationToken.None);

        Assert.Equal("access", result.AccessToken);
        Assert.Equal(1, target.LoginCalls);
        var invocation = Assert.Single(interceptor.Invocations);
        Assert.Equal(typeof(IMotteAuthApplicationService), invocation.TargetType);
        Assert.Equal(nameof(IMotteAuthApplicationService.LoginAsync), invocation.MethodName);
        Assert.Same(request, invocation.Arguments[0]);
        Assert.Equal(CancellationToken.None, invocation.Arguments[1]);
        Assert.Same(EmptyServiceProvider.Instance, invocation.Services);
    }

    [Fact]
    public async Task GeneratedAuthProxy_InterceptsNonGenericValueTask()
    {
        var target = new StubAuthService();
        var interceptor = new RecordingInterceptor();
        var proxy = MotteAuthApplicationServiceProxy.Create(
            target,
            EmptyServiceProvider.Instance,
            interceptor);

        await proxy.LogoutAsync(new MotteRefreshRequest { RefreshToken = "refresh" }, CancellationToken.None);

        Assert.Equal(1, target.LogoutCalls);
        var invocation = Assert.Single(interceptor.Invocations);
        Assert.Equal(nameof(IMotteAuthApplicationService.LogoutAsync), invocation.MethodName);
    }

    [Fact]
    public async Task GeneratedAuthProxy_RunsInterceptorsInRegistrationOrder()
    {
        var order = new List<string>();
        var first = new OrderInterceptor("first", order);
        var second = new OrderInterceptor("second", order);
        var proxy = MotteAuthApplicationServiceProxy.Create(
            new StubAuthService(),
            EmptyServiceProvider.Instance,
            first,
            second);

        await proxy.RefreshAsync(new MotteRefreshRequest { RefreshToken = "refresh" }, CancellationToken.None);

        Assert.Equal(
            ["first:before", "second:before", "second:after", "first:after"],
            order);
    }

    [Fact]
    public async Task GeneratedAuthProxy_PropagatesTargetFailureThroughInterceptor()
    {
        var target = new StubAuthService
        {
            LoginFailure = new MotteHttpException(401, "Identity.InvalidCredentials", "Bad credentials."),
        };
        var interceptor = new RecordingInterceptor();
        var proxy = MotteAuthApplicationServiceProxy.Create(
            target,
            EmptyServiceProvider.Instance,
            interceptor);

        var exception = await Assert.ThrowsAsync<MotteHttpException>(async () =>
            await proxy.LoginAsync(new MotteLoginRequest { UserName = "ada", Password = "wrong" }, CancellationToken.None));

        Assert.Equal("Identity.InvalidCredentials", exception.Code);
        Assert.Single(interceptor.Invocations);
    }

    [Fact]
    public async Task GeneratedAuthProxy_CopiesInterceptorArray()
    {
        var order = new List<string>();
        var first = new OrderInterceptor("first", order);
        var second = new OrderInterceptor("second", order);
        var interceptors = new IMotteProxyInterceptor[] { first };
        var proxy = MotteAuthApplicationServiceProxy.Create(
            new StubAuthService(),
            EmptyServiceProvider.Instance,
            interceptors);

        interceptors[0] = second;
        await proxy.LogoutAsync(new MotteRefreshRequest { RefreshToken = "refresh" }, CancellationToken.None);

        Assert.Equal(["first:before", "first:after"], order);
    }

    [Fact]
    public void GeneratedAuthProxy_RejectsNullInterceptor()
    {
        Assert.Throws<ArgumentNullException>(() =>
            MotteAuthApplicationServiceProxy.Create(
                new StubAuthService(),
                EmptyServiceProvider.Instance,
                new IMotteProxyInterceptor[] { null! }));
    }

    [Fact]
    public async Task GeneratedAuthProxy_CallsTargetWithoutInterceptors()
    {
        var target = new StubAuthService();
        var proxy = MotteAuthApplicationServiceProxy.Create(target, EmptyServiceProvider.Instance);

        var result = await proxy.LoginAsync(
            new MotteLoginRequest { UserName = "ada", Password = "secret" },
            CancellationToken.None);

        Assert.Equal("access", result.AccessToken);
        Assert.Equal(1, target.LoginCalls);
    }

    [Fact]
    public async Task GeneratedProxy_SupportsTaskSyncAndVoidShapes()
    {
        var target = new TestService();
        var order = new List<string>();
        var proxy = MotteProxyTestServiceProxy.Create(
            target,
            EmptyServiceProvider.Instance,
            new OrderInterceptor("all", order));

        await proxy.RunTaskAsync(1);
        var text = await proxy.EchoTaskAsync("echo");
        var count = await proxy.CountValueTaskAsync(2);
        proxy.Reset();
        var sum = proxy.Add(1, 2);

        Assert.Equal(1, target.Runs);
        Assert.Equal("echo", text);
        Assert.Equal(2, count);
        Assert.Equal(1, target.Resets);
        Assert.Equal(3, sum);
        Assert.Equal(10, order.Count);
    }

    private sealed class TestService : IMotteProxyTestService
    {
        public int Runs { get; private set; }

        public int Resets { get; private set; }

        public Task RunTaskAsync(int value)
        {
            Runs++;
            return Task.CompletedTask;
        }

        public Task<string> EchoTaskAsync(string value)
            => Task.FromResult(value);

        public ValueTask<int> CountValueTaskAsync(int value)
            => ValueTask.FromResult(value);

        public void Reset()
        {
            Resets++;
        }

        public int Add(int left, int right) => left + right;
    }

    private sealed class RecordingInterceptor : IMotteProxyInterceptor
    {
        public List<MotteProxyInvocation> Invocations { get; } = [];

        public ValueTask<object?> InvokeAsync(MotteProxyInvocation invocation, Func<ValueTask<object?>> next)
        {
            Invocations.Add(invocation);
            return next();
        }
    }

    private sealed class OrderInterceptor(string name, List<string> order) : IMotteProxyInterceptor
    {
        public async ValueTask<object?> InvokeAsync(MotteProxyInvocation invocation, Func<ValueTask<object?>> next)
        {
            order.Add(name + ":before");
            try
            {
                return await next();
            }
            finally
            {
                order.Add(name + ":after");
            }
        }
    }

    private sealed class StubAuthService : IMotteAuthApplicationService
    {
        public int LoginCalls { get; private set; }

        public int LogoutCalls { get; private set; }

        public Exception? LoginFailure { get; init; }

        public ValueTask<MotteAuthTokenResponse> LoginAsync(
            MotteLoginRequest request,
            CancellationToken cancellationToken)
        {
            LoginCalls++;
            if (LoginFailure is not null)
            {
                throw LoginFailure;
            }

            return ValueTask.FromResult(Token());
        }

        public ValueTask<MotteAuthTokenResponse> RefreshAsync(
            MotteRefreshRequest request,
            CancellationToken cancellationToken)
            => ValueTask.FromResult(Token());

        public ValueTask LogoutAsync(MotteRefreshRequest request, CancellationToken cancellationToken)
        {
            LogoutCalls++;
            return ValueTask.CompletedTask;
        }

        private static MotteAuthTokenResponse Token()
            => new("access", DateTime.UtcNow.AddMinutes(5), "refresh");
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public static EmptyServiceProvider Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }
}

[MotteProxy]
internal interface IMotteProxyTestService
{
    Task RunTaskAsync(int value);

    Task<string> EchoTaskAsync(string value);

    ValueTask<int> CountValueTaskAsync(int value);

    void Reset();

    int Add(int left, int right);
}
