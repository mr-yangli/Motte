using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Motte.AspNetCore;
using Motte.Localization;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.Validation;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Covers the provider-neutral localization contracts, the embedded JSON implementation, request culture
/// negotiation, and localized error envelopes.
/// </summary>
public sealed class MotteLocalizationTests
{
    [Fact]
    public void Options_DefaultToSimplifiedChineseWithThreeSupportedCultures()
    {
        var options = new MotteLocalizationOptions();
        options.Validate();

        Assert.Equal(MotteCultures.SimplifiedChinese, options.DefaultCulture);
        Assert.Equal(
            [MotteCultures.SimplifiedChinese, MotteCultures.TraditionalChinese, MotteCultures.English],
            options.SupportedCultures);
        Assert.Empty(options.TenantDefaultCultures);
    }

    [Fact]
    public void Options_ValidationRejectsInvalidAndUnlistedCultures()
    {
        var unsupportedDefault = new MotteLocalizationOptions { DefaultCulture = MotteCultures.English };
        unsupportedDefault.SupportedCultures.Remove(MotteCultures.English);
        Assert.Contains(
            nameof(MotteLocalizationOptions.DefaultCulture),
            Assert.Throws<InvalidOperationException>(unsupportedDefault.Validate).Message,
            StringComparison.Ordinal);

        var invalidCulture = new MotteLocalizationOptions();
        invalidCulture.SupportedCultures.Add("not-a-culture");
        Assert.Contains(
            "not-a-culture",
            Assert.Throws<InvalidOperationException>(invalidCulture.Validate).Message,
            StringComparison.Ordinal);

        var duplicateCulture = new MotteLocalizationOptions();
        duplicateCulture.SupportedCultures.Add(MotteCultures.English);
        Assert.Contains(
            "more than once",
            Assert.Throws<InvalidOperationException>(duplicateCulture.Validate).Message,
            StringComparison.Ordinal);

        var unlistedTenantCulture = new MotteLocalizationOptions();
        unlistedTenantCulture.TenantDefaultCultures["acme"] = "fr";
        Assert.Contains(
            "TenantDefaultCultures",
            Assert.Throws<InvalidOperationException>(unlistedTenantCulture.Validate).Message,
            StringComparison.Ordinal);

        var blankTenantKey = new MotteLocalizationOptions();
        blankTenantKey.TenantDefaultCultures[" "] = MotteCultures.English;
        Assert.Contains(
            "blank tenant key",
            Assert.Throws<InvalidOperationException>(blankTenantKey.Validate).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Module_BindsLocalizationOptionsFromConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:Localization:DefaultCulture"] = "en",
                ["Motte:Localization:SupportedCultures:0"] = "en",
                ["Motte:Localization:SupportedCultures:1"] = "fr",
                ["Motte:Localization:TenantDefaultCultures:acme"] = "fr",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddMotteApplication<LocalizationTestHostModule>(configuration);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<MotteLocalizationOptions>>().Value;
        Assert.Equal("en", options.DefaultCulture);
        Assert.Equal(["en", "fr"], options.SupportedCultures);
        Assert.Equal("fr", options.TenantDefaultCultures["acme"]);

        var resolver = provider.GetRequiredService<IMotteCultureResolver>();
        Assert.True(resolver.TryResolve("fr-CA", out var french));
        Assert.Equal("fr", french.Name);
        Assert.Equal("fr", resolver.Resolve(null, "acme").Name);
    }

    [Fact]
    public async Task Module_InvalidConfigurationFailsBeforeTheApplicationStarts()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:Localization:DefaultCulture"] = "not-a-culture",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddMotteApplication<LocalizationTestHostModule>(configuration);
        await using var provider = services.BuildServiceProvider();
        var application = provider.GetRequiredService<MotteApplication>();

        var failure = await Assert.ThrowsAsync<MotteModuleException>(
            async () => await application.InitializeAsync(TestContext.Current.CancellationToken));

        Assert.Contains("DefaultCulture", failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void CultureResolver_ResolvesExactParentChainTenantAndApplicationFallbacks()
    {
        using var provider = CreateProvider(options =>
        {
            options.TenantDefaultCultures["acme"] = MotteCultures.TraditionalChinese;
        });
        var resolver = provider.GetRequiredService<IMotteCultureResolver>();

        Assert.Equal(
            [MotteCultures.SimplifiedChinese, MotteCultures.TraditionalChinese, MotteCultures.English],
            resolver.SupportedCultures.Select(static culture => culture.Name));
        Assert.Equal(MotteCultures.SimplifiedChinese, resolver.DefaultCulture.Name);

        Assert.True(resolver.TryResolve("zh-Hans", out var exact));
        Assert.Equal("zh-Hans", exact.Name);
        Assert.True(resolver.TryResolve("zh-CN", out var simplified));
        Assert.Equal("zh-Hans", simplified.Name);
        Assert.True(resolver.TryResolve("zh-TW", out var traditional));
        Assert.Equal("zh-Hant", traditional.Name);
        Assert.True(resolver.TryResolve("en-US", out var english));
        Assert.Equal("en", english.Name);
        Assert.False(resolver.TryResolve("fr-FR", out _));

        Assert.Equal("en", resolver.Resolve("en-US", "acme").Name);
        Assert.Equal("zh-Hant", resolver.Resolve("fr-FR", "acme").Name);
        Assert.Equal("zh-Hant", resolver.Resolve(null, "acme").Name);
        Assert.Equal("zh-Hans", resolver.Resolve("fr-FR", "unknown").Name);
        Assert.Equal("zh-Hans", resolver.Resolve(CultureInfo.GetCultureInfo("fr-FR")).Name);
    }

    [Fact]
    public void StringLocalizer_UsesNamedResourceAndSharedFallback()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();
        var localizer = scope.ServiceProvider.GetRequiredService<IMotteStringLocalizer>();
        var english = CultureInfo.GetCultureInfo(MotteCultures.English);
        var traditional = CultureInfo.GetCultureInfo(MotteCultures.TraditionalChinese);

        var defaultChinese = localizer.GetString("ValidationFailed");
        Assert.False(defaultChinese.ResourceNotFound);
        Assert.Equal("zh-Hans", defaultChinese.Culture.Name);
        Assert.Equal("输入包含无效内容，验证失败。", defaultChinese.Value);

        var chinese = localizer.GetString("Validation.Invalid", CultureInfo.GetCultureInfo("zh-Hans"));
        Assert.Equal("该值无效。", chinese.Value);

        var translated = localizer.GetString("ValidationFailed", traditional);
        Assert.Equal("zh-Hant", translated.Culture.Name);
        Assert.Equal("輸入包含無效內容，驗證失敗。", translated.Value);

        var namedEnglish = localizer.GetString("Orders", "Order.NotFound", english);
        Assert.Equal("Order not found.", namedEnglish.Value);
        Assert.False(namedEnglish.ResourceNotFound);

        // No Traditional resource exists for Orders, so the lookup falls back to the application default.
        var namedFallback = localizer.GetString("Orders", "Order.NotFound", traditional);
        Assert.Equal("zh-Hant", namedFallback.Culture.Name);
        Assert.Equal("未找到订单。", namedFallback.Value);

        // A missing key in the named resource then falls back to the framework's shared resource.
        var sharedFallback = localizer.GetString("Orders", "ValidationFailed", english);
        Assert.Equal("One or more validation errors occurred.", sharedFallback.Value);
        Assert.False(sharedFallback.ResourceNotFound);

        var missing = localizer.GetString("Orders", "Missing.Key", english);
        Assert.True(missing.ResourceNotFound);
        Assert.Equal("Missing.Key", missing.Value);

        // Unsupported explicit cultures resolve to the application default instead of being trusted.
        var unsupported = localizer.GetString("ValidationFailed", CultureInfo.GetCultureInfo("fr-FR"));
        Assert.Equal("zh-Hans", unsupported.Culture.Name);
        Assert.Equal("输入包含无效内容，验证失败。", unsupported.Value);
    }

    [Fact]
    public async Task AmbientCulture_RestoresOnDisposeAndDoesNotFlowToBackgroundWork()
    {
        using var provider = CreateProvider();
        var current = provider.GetRequiredService<IMotteCurrentCulture>();
        var localizer = provider.GetRequiredService<IMotteStringLocalizer>();
        var english = CultureInfo.GetCultureInfo(MotteCultures.English);
        var traditional = CultureInfo.GetCultureInfo(MotteCultures.TraditionalChinese);

        Assert.Equal(MotteCultures.SimplifiedChinese, current.Culture.Name);
        Assert.Throws<ArgumentException>(
            () => current.Change(CultureInfo.GetCultureInfo("fr-FR")));

        using (current.Change(english))
        {
            Assert.Equal("en", current.Culture.Name);
            Assert.Equal("One or more validation errors occurred.", localizer.GetString("ValidationFailed").Value);

            using (current.Change(traditional))
            {
                Assert.Equal("zh-Hant", current.Culture.Name);
            }

            Assert.Equal("en", current.Culture.Name);

            Task<string> background;
            using (ExecutionContext.SuppressFlow())
            {
                background = Task.Run(() => current.Culture.Name);
            }

            // A background flow starts with the configured default, not the request's ambient culture.
            Assert.Equal(MotteCultures.SimplifiedChinese, await background);

            // Localizing a notification for another target passes the target culture explicitly.
            Assert.Equal(
                "輸入包含無效內容，驗證失敗。",
                localizer.GetString("ValidationFailed", traditional).Value);
        }

        Assert.Equal(MotteCultures.SimplifiedChinese, current.Culture.Name);
    }

    [Fact]
    public async Task RequestLocalization_OnlyUsesConfiguredSourcesAndSupportedCultures()
    {
        await using var defaultSources = await StartAsync();
        using (var client = CreateClient(defaultSources))
        {
            var culture = await GetTextAsync(client, "/culture", acceptLanguage: "en-US,en;q=0.9");
            Assert.StartsWith("zh-Hans|zh-Hans|", culture, StringComparison.Ordinal);
        }

        await using var configured = await StartAsync(static pipeline =>
        {
            pipeline.UseAcceptLanguageHeader = true;
            pipeline.CultureCookieName = "motte.culture";
        });
        using var configuredClient = CreateClient(configured);

        var negotiated = await GetTextAsync(
            configuredClient,
            "/culture",
            acceptLanguage: "en-US,en;q=0.9");
        Assert.StartsWith("en|en|One or more validation errors occurred.", negotiated, StringComparison.Ordinal);

        var weighted = await GetTextAsync(
            configuredClient,
            "/culture",
            acceptLanguage: "en;q=0.4, zh-TW;q=0.9");
        Assert.StartsWith("zh-Hant|zh-Hant|", weighted, StringComparison.Ordinal);

        var unsupportedHeader = await GetTextAsync(
            configuredClient,
            "/culture",
            acceptLanguage: "fr-FR,de;q=0.8");
        Assert.StartsWith("zh-Hans|zh-Hans|", unsupportedHeader, StringComparison.Ordinal);

        var cookieWins = await GetTextAsync(
            configuredClient,
            "/culture",
            acceptLanguage: "en",
            cookie: "zh-Hans");
        Assert.StartsWith("zh-Hans|zh-Hans|", cookieWins, StringComparison.Ordinal);

        var invalidCookieFallsThrough = await GetTextAsync(
            configuredClient,
            "/culture",
            acceptLanguage: "en",
            cookie: "fr-FR");
        Assert.StartsWith("en|en|", invalidCookieFallsThrough, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RequestLocalization_FallsBackToTenantThenApplicationDefault()
    {
        await using var application = await StartAsync(static pipeline => pipeline.UseAcceptLanguageHeader = true);
        using var client = CreateClient(application);

        var tenantDefault = await GetTextAsync(
            client,
            "/culture",
            acceptLanguage: "fr-FR",
            host: "acme.test");
        Assert.StartsWith("zh-Hant|zh-Hant|", tenantDefault, StringComparison.Ordinal);

        var explicitSourceOverridesTenant = await GetTextAsync(
            client,
            "/culture",
            acceptLanguage: "en",
            host: "acme.test");
        Assert.StartsWith("en|en|", explicitSourceOverridesTenant, StringComparison.Ordinal);

        var applicationDefault = await GetTextAsync(
            client,
            "/culture",
            acceptLanguage: "fr-FR",
            host: "other.test");
        Assert.StartsWith("zh-Hans|zh-Hans|", applicationDefault, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExceptionHandler_KeepsStableCodesAndLocalizesPublicMessages()
    {
        await using var application = await StartAsync(static pipeline => pipeline.UseAcceptLanguageHeader = true);
        using var client = CreateClient(application);

        using var knownResponse = await SendAsync(client, "/validation/known", acceptLanguage: "en");
        Assert.Equal(HttpStatusCode.BadRequest, knownResponse.StatusCode);
        using (var document = JsonDocument.Parse(
                   await knownResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
            var root = document.RootElement;
            Assert.Equal("ValidationFailed", root.GetProperty("code").GetString());
            Assert.Equal("One or more validation errors occurred.", root.GetProperty("message").GetString());
            var error = Assert.Single(root.GetProperty("data").EnumerateArray());
            Assert.Equal("Name", error.GetProperty("memberName").GetString());
            Assert.Equal(MotteValidationError.DefaultCode, error.GetProperty("code").GetString());
            Assert.Equal("The value is invalid.", error.GetProperty("message").GetString());
        }

        using var traditionalResponse = await SendAsync(client, "/validation/known", acceptLanguage: "zh-Hant");
        Assert.Equal(HttpStatusCode.BadRequest, traditionalResponse.StatusCode);
        using (var document = JsonDocument.Parse(
                   await traditionalResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
            var root = document.RootElement;
            Assert.Equal("ValidationFailed", root.GetProperty("code").GetString());
            Assert.Equal("輸入包含無效內容，驗證失敗。", root.GetProperty("message").GetString());
            var error = Assert.Single(root.GetProperty("data").EnumerateArray());
            Assert.Equal("該值無效。", error.GetProperty("message").GetString());
        }

        using var customResponse = await SendAsync(client, "/validation/custom", acceptLanguage: "en");
        Assert.Equal(HttpStatusCode.BadRequest, customResponse.StatusCode);
        using (var document = JsonDocument.Parse(
                   await customResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
            var error = Assert.Single(document.RootElement.GetProperty("data").EnumerateArray());
            Assert.Equal("Orders.Custom", error.GetProperty("code").GetString());
            Assert.Equal("custom message", error.GetProperty("message").GetString());
        }

        using var unhandledResponse = await SendAsync(client, "/fault/unhandled", acceptLanguage: "en");
        Assert.Equal(HttpStatusCode.InternalServerError, unhandledResponse.StatusCode);
        using (var document = JsonDocument.Parse(
                   await unhandledResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
            Assert.Equal("InternalServerError", document.RootElement.GetProperty("code").GetString());
            Assert.Equal("An unexpected error occurred.", document.RootElement.GetProperty("message").GetString());
            Assert.DoesNotContain("private detail", document.RootElement.GetRawText(), StringComparison.Ordinal);
        }

        using var payloadResponse = await SendAsync(client, "/fault/too-large", acceptLanguage: "en");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, payloadResponse.StatusCode);
        using (var document = JsonDocument.Parse(
                   await payloadResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
            Assert.Equal("PayloadTooLarge", document.RootElement.GetProperty("code").GetString());
            Assert.Equal(
                "The request body exceeds the allowed size.",
                document.RootElement.GetProperty("message").GetString());
        }
    }

    static ServiceProvider CreateProvider(Action<MotteLocalizationOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<LocalizationTestHostModule>();
        if (configure is not null)
        {
            services.Configure(configure);
        }

        return services.BuildServiceProvider();
    }

    static async Task<WebApplication> StartAsync(Action<MotteAspNetCoreOptions>? configurePipeline = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddMotteApplication<LocalizationPipelineHostModule>();
        builder.Services.Configure<MotteMultiTenancyOptions>(options =>
        {
            options.Tenants.Add(new TenantDefinition { Id = 1, Key = "acme", Name = "Acme" });
            options.DomainMappings.Add(new TenantDomainMapping("acme.test", "acme"));
        });
        builder.Services.Configure<MotteLocalizationOptions>(options =>
        {
            options.TenantDefaultCultures["acme"] = MotteCultures.TraditionalChinese;
        });

        var application = builder.Build();
        application.UseMottePipeline(configurePipeline);
        application.MapGet("/culture", (
            IMotteCurrentCulture currentCulture,
            IMotteStringLocalizer localizer) =>
        {
            var message = localizer.GetString("ValidationFailed").Value;
            return Microsoft.AspNetCore.Http.Results.Text(
                $"{currentCulture.Culture.Name}|{CultureInfo.CurrentCulture.Name}|{message}");
        });
        application.MapGet("/validation/known", (HttpContext _) =>
            throw new MotteValidationException(
            [
                new MotteValidationError(
                    "Name",
                    MotteValidationError.DefaultCode,
                    "Name is required."),
            ]));
        application.MapGet("/validation/custom", (HttpContext _) =>
            throw new MotteValidationException(
            [
                new MotteValidationError("Name", "Orders.Custom", "custom message"),
            ]));
        application.MapGet("/fault/unhandled", (HttpContext _) =>
            throw new InvalidOperationException("private detail"));
        application.MapGet("/fault/too-large", (HttpContext _) =>
            throw new BadHttpRequestException("body too large", StatusCodes.Status413PayloadTooLarge));

        await application.StartAsync(TestContext.Current.CancellationToken);
        return application;
    }

    static HttpClient CreateClient(WebApplication application)
    {
        var address = application.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        return new HttpClient { BaseAddress = new Uri(address) };
    }

    static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string path,
        string? acceptLanguage = null,
        string? cookie = null,
        string? host = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (acceptLanguage is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Language", acceptLanguage);
        }

        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", $"motte.culture={cookie}");
        }

        if (host is not null)
        {
            request.Headers.Host = host;
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    static async Task<string> GetTextAsync(
        HttpClient client,
        string path,
        string? acceptLanguage = null,
        string? cookie = null,
        string? host = null)
    {
        using var response = await SendAsync(client, path, acceptLanguage, cookie, host);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return text;
    }

    [DependsOn(typeof(MotteLocalizationModule))]
    sealed class LocalizationTestHostModule : MotteModule;

    [DependsOn(typeof(MotteAspNetCoreModule), typeof(MotteLocalizationModule))]
    sealed class LocalizationPipelineHostModule : MotteModule;
}
