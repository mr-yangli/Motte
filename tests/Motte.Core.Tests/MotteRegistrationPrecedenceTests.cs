using Microsoft.Extensions.DependencyInjection;
using Motte.AspNetCore;
using Motte.AspNetCore.Security;
using Motte.Authorization;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.Security;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the registration precedence the design states as "an explicit registration wins". A module is
/// allowed to improve on another module's placeholder — that is how the web subject beats the ambient one
/// and how account data beats a deny-all membership check. It is not allowed to silently discard what the
/// deployment registered, because the host learns about that from behavior, weeks later, not from a message.
/// </summary>
public sealed class MotteRegistrationPrecedenceTests
{
    [Fact]
    public void WebModuleReplacesTheAmbientSubjectDefault()
    {
        using var provider = Build(static services => { });
        using var scope = provider.CreateScope();

        Assert.IsType<HttpContextCurrentUser>(scope.ServiceProvider.GetRequiredService<ICurrentUser>());
    }

    [Fact]
    public void HostRegisteredSubjectSurvivesTheWebModule()
    {
        using var provider = Build(static services => services.AddScoped<ICurrentUser, TestCurrentUser>());
        using var scope = provider.CreateScope();

        Assert.IsType<TestCurrentUser>(scope.ServiceProvider.GetRequiredService<ICurrentUser>());
    }

    [Fact]
    public void HostRegisteredFactorySurvivesTheWebModule()
    {
        // A factory cannot be attributed to a type, so the framework does not guess that it is its own.
        using var provider = Build(static services =>
            services.AddSingleton<ICurrentUser>(static _ => new TestCurrentUser("host", "host")));
        using var scope = provider.CreateScope();

        Assert.Equal("host", scope.ServiceProvider.GetRequiredService<ICurrentUser>().Id);
    }

    static ServiceProvider Build(Action<IServiceCollection> configure)
    {
        return Compose(configure).BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    static IServiceCollection Compose(Action<IServiceCollection> configure)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddHttpContextAccessor();
        configure(services);
        services.AddMotteApplication<PrecedenceHostModule>();
        return services;
    }

    static ServiceDescriptor Descriptor(IServiceCollection services, Type contract)
    {
        // The last registration is the one the container would serve.
        return services.LastOrDefault(descriptor => descriptor.ServiceType == contract)
            ?? throw new InvalidOperationException($"Nothing registered for {contract.Name}.");
    }
}

/// <summary>
/// The two modules whose registrations are under test, composed in the order a real web host composes them
/// so the precedence question is the only variable.
/// </summary>
[DependsOn(
    typeof(MotteAspNetCoreModule),
    typeof(MotteAuthorizationModule),
    typeof(MotteMultiTenancyModule))]
sealed class PrecedenceHostModule : MotteModule;
