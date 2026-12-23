using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Motte.AspNetCore;
using Motte.Modularity;
using Xunit;

namespace Motte.Core.Tests;

public sealed class MotteApplicationInitializationTests
{
    [Fact]
    public async Task ExplicitInitialization_ExposesBuildersAndPipesModuleMiddlewareAndEndpoints()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(TimeProvider.System);
        var probe = new InitializationProbe();
        builder.Services.AddSingleton(probe);
        builder.Services.AddMotteApplication<InitializationHostModule>();

        var application = builder.Build();
        var started = false;
        try
        {
            application.UseMottePipeline();
            await application.InitializeMotteApplicationAsync(TestContext.Current.CancellationToken);

            Assert.True(application.Services.GetRequiredService<MotteApplication>().IsInitialized);
            Assert.Same(application, probe.Application);
            Assert.Same(application, probe.WebApplication);
            Assert.Same(application, probe.EndpointRouteBuilder);
            Assert.Same(application, probe.Host);
            Assert.NotNull(probe.Environment);
            Assert.NotNull(probe.Configuration);
            Assert.NotNull(probe.LoggerFactory);

            // The hosted service must observe the completed initialization instead of running modules again.
            await application.StartAsync(TestContext.Current.CancellationToken);
            started = true;
            var address = application.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var response = await client.GetAsync("/module-init/ping", TestContext.Current.CancellationToken);

            Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}");
            Assert.Equal(
                "mapped-during-initialization",
                await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            Assert.Equal("active", Assert.Single(response.Headers.GetValues("X-Module")));
        }
        finally
        {
            if (started)
            {
                await application.StopAsync(TestContext.Current.CancellationToken);
            }

            await application.DisposeAsync();
        }
    }

    [Fact]
    public void AccessorsBeforeExplicitInitialization_OrNullReturnNullAndRequiredVariantsExplainTheFix()
    {
        var services = new ServiceCollection();
        services.AddMotteApplication<InitializationHostModule>();
        using var provider = services.BuildServiceProvider();
        var context = new MotteApplicationContext(provider, typeof(InitializationHostModule));

        Assert.Null(context.GetApplicationBuilderOrNull());
        Assert.Null(context.GetWebApplicationOrNull());
        Assert.Null(context.GetEndpointRouteBuilderOrNull());
        Assert.Null(context.GetHostOrNull());

        var failure = Assert.Throws<InvalidOperationException>(() => context.GetApplicationBuilder());
        Assert.Contains("InitializeMotteApplicationAsync", failure.Message, StringComparison.Ordinal);
    }
}

sealed class InitializationProbe
{
    public IApplicationBuilder? Application { get; set; }

    public WebApplication? WebApplication { get; set; }

    public IHost? Host { get; set; }

    public IEndpointRouteBuilder? EndpointRouteBuilder { get; set; }

    public IWebHostEnvironment? Environment { get; set; }

    public IConfiguration? Configuration { get; set; }

    public ILoggerFactory? LoggerFactory { get; set; }
}

[DependsOn(typeof(MotteAspNetCoreModule))]
sealed class InitializationHostModule : MotteModule
{
    public override ValueTask OnApplicationInitializationAsync(
        MotteApplicationContext context,
        CancellationToken cancellationToken)
    {
        var probe = context.Services.GetRequiredService<InitializationProbe>();
        probe.Application = context.GetApplicationBuilder();
        probe.WebApplication = context.GetWebApplication();
        probe.Host = context.GetHost();
        probe.EndpointRouteBuilder = context.GetEndpointRouteBuilder();
        probe.Environment = context.GetEnvironment();
        probe.Configuration = context.GetConfiguration();
        probe.LoggerFactory = context.GetLoggerFactory();

        context.GetApplicationBuilder().Use(async (httpContext, next) =>
        {
            httpContext.Response.Headers["X-Module"] = "active";
            await next();
        });
        context.GetEndpointRouteBuilder().MapGet("/module-init/ping", () => "mapped-during-initialization");
        return ValueTask.CompletedTask;
    }
}
