using Microsoft.Extensions.DependencyInjection;
using Motte.Application.Services;
using Motte.DependencyInjection;
using Motte.Modularity;
using Xunit;

namespace Motte.Core.Tests;

public sealed class MotteLazyServiceProviderTests
{
    [Fact]
    public void ResolvedServicesAreCachedPerProviderInstance()
    {
        var services = new ServiceCollection();
        services.AddTransient<LazyProbeCounter>();
        services.AddKeyedSingleton<string>("key", "value");
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var lazy = new MotteLazyServiceProvider(scope.ServiceProvider);

        var first = lazy.LazyGetRequiredService<LazyProbeCounter>();
        var second = lazy.LazyGetRequiredService<LazyProbeCounter>();

        Assert.Same(first, second);
        Assert.NotSame(first, scope.ServiceProvider.GetRequiredService<LazyProbeCounter>());
        Assert.Same(scope.ServiceProvider, lazy.LazyGetRequiredService<IServiceProvider>());
        Assert.Equal("value", lazy.GetRequiredKeyedService<string>("key"));
        Assert.Null(lazy.LazyGetService<LazyProbeDependency>());
        var fallback = new LazyProbeDependency();
        Assert.Same(fallback, lazy.LazyGetService<LazyProbeDependency>(fallback));
    }

    [Fact]
    public void MissingServiceKeepsOptionalAndRequiredSemanticsInEitherOrder()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var scope = provider.CreateScope();

        var optionalFirst = new MotteLazyServiceProvider(scope.ServiceProvider);
        Assert.Null(optionalFirst.LazyGetService<LazyProbeDependency>());
        Assert.Throws<InvalidOperationException>(() => optionalFirst.LazyGetRequiredService<LazyProbeDependency>());

        var requiredFirst = new MotteLazyServiceProvider(scope.ServiceProvider);
        Assert.Throws<InvalidOperationException>(() => requiredFirst.LazyGetRequiredService<LazyProbeDependency>());
        Assert.Null(requiredFirst.LazyGetService<LazyProbeDependency>());
    }

    [Fact]
    public void FactoryBackedServiceRunsOnceAndIsCached()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var lazy = new MotteLazyServiceProvider(scope.ServiceProvider);
        var calls = 0;

        var first = lazy.LazyGetService<LazyProbeCounter>(_ =>
        {
            calls++;
            return new LazyProbeCounter();
        });
        var second = lazy.LazyGetService<LazyProbeCounter>(_ =>
        {
            calls++;
            return new LazyProbeCounter();
        });

        Assert.Equal(1, calls);
        Assert.Same(first, second);
    }

    [Fact]
    public void AddMotteApplicationInjectsLazyServiceProviderIntoMarkedProperties()
    {
        var services = new ServiceCollection();
        services.AddTransient<LazyProbeCounter>();
        services.AddTransient<LazyProbeDependency>();
        services.AddScoped<LazyProbeAppService>();
        services.AddTransient<LazyInjectProbe>();
        services.AddMotteApplication<LazyProviderHostModule>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        var appService = scope.ServiceProvider.GetRequiredService<LazyProbeAppService>();
        Assert.NotNull(appService.Provider);
        Assert.NotSame(appService.Provider, scope.ServiceProvider.GetRequiredService<IMotteLazyServiceProvider>());
        Assert.Same(appService.Resolve<LazyProbeCounter>(), appService.Resolve<LazyProbeCounter>());
        Assert.NotSame(
            appService.Resolve<LazyProbeCounter>(),
            scope.ServiceProvider.GetRequiredService<LazyProbeCounter>());

        var firstProbe = scope.ServiceProvider.GetRequiredService<LazyInjectProbe>();
        var secondProbe = scope.ServiceProvider.GetRequiredService<LazyInjectProbe>();
        Assert.NotNull(firstProbe.Dependency);
        Assert.NotNull(secondProbe.Dependency);
        Assert.NotSame(firstProbe.Dependency, secondProbe.Dependency);
    }

    [Fact]
    public void MissingPropertyDependencyFailsWithThePropertyName()
    {
        var services = new ServiceCollection();
        services.AddScoped<LazyMissingInjectProbe>();
        services.AddMotteApplication<LazyProviderHostModule>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        var exception = Assert.Throws<InvalidOperationException>(
            () => scope.ServiceProvider.GetRequiredService<LazyMissingInjectProbe>());

        Assert.Contains(nameof(LazyMissingInjectProbe.Dependency), exception.Message);
        Assert.Contains(nameof(LazyProbeDependency), exception.Message);
    }
}

public sealed class LazyProviderHostModule : MotteModule;

public sealed class LazyProbeCounter;

public sealed class LazyProbeDependency;

public sealed class LazyProbeAppService : ApplicationService
{
    public IMotteLazyServiceProvider Provider => LazyServiceProvider;

    public T Resolve<T>()
        where T : notnull => LazyServiceProvider.LazyGetRequiredService<T>();
}

public sealed class LazyInjectProbe
{
    [MotteInject]
    public LazyProbeDependency Dependency { get; set; } = default!;
}

public sealed class LazyMissingInjectProbe
{
    [MotteInject]
    public LazyProbeDependency Dependency { get; set; } = default!;
}
