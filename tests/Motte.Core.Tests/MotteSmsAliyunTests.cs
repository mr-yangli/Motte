using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AlibabaCloud.OpenApiClient.Models;
using AlibabaCloud.SDK.Dysmsapi20170525;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Motte.Health;
using Motte.Modularity;
using Motte.Results;
using Motte.Sms;
using Motte.Sms.Aliyun;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the Aliyun SMS provider over the real Dysmsapi SDK talking to a local HTTP endpoint: template fields,
/// mapped errors, bounded retries, receipt queries, probe and option validation, without live credentials.
/// </summary>
public sealed class MotteSmsAliyunTests
{
    const string Phone = "13800138000";

    static MotteSmsMessage Message(
        string? idempotencyKey = "idem-1",
        string? correlationId = null,
        IReadOnlyDictionary<string, string>? parameters = null,
        string phone = Phone) => new()
    {
        PhoneNumber = phone,
        TemplateCode = "SMS_123456",
        TemplateParameters = parameters ?? new Dictionary<string, string> { ["code"] = "123456", ["expire"] = "5" },
        Purpose = MotteSmsPurpose.Verification,
        IdempotencyKey = idempotencyKey,
        CorrelationId = correlationId,
    };

    static MotteAliyunSmsOptions BaseOptions(Action<MotteAliyunSmsOptions>? configure = null)
    {
        var options = new MotteAliyunSmsOptions
        {
            AccessKeyId = "access-key",
            AccessKeySecret = "access-secret",
            SignName = "Motte",
            MaxAttempts = 3,
            RetryBackoffMilliseconds = 0,
        };
        configure?.Invoke(options);
        options.Validate();
        return options;
    }

    static SmsHarness CreateHarness(Action<MotteAliyunSmsOptions>? configure = null)
    {
        var server = new FakeAliyunSmsServer();
        var options = BaseOptions(configure);
        var factory = new LocalAliyunSmsClientFactory(server.Port);
        var sender = new MotteAliyunSmsSender(OptionsFactory.Create(options), factory);
        return new SmsHarness(server, factory, sender, options);
    }

    static FakeAliyunSmsResponse SuccessResponse(string bizId = "biz-123", string requestId = "req-123")
        => new(200, $$"""{"Code":"OK","Message":"OK","BizId":"{{bizId}}","RequestId":"{{requestId}}"}""");

    static FakeAliyunSmsResponse ReceiptResponse(int sendStatus, string outId = "idem-1")
        => new(200, $$$"""
            {"Code":"OK","Message":"OK","RequestId":"req-q","TotalCount":"1",
             "SmsSendDetailDTOs":{"SmsSendDetailDTO":[
               {"SendStatus":{{{sendStatus}}},"ErrCode":"DELIVERED","PhoneNum":"{{{Phone}}}","TemplateCode":"SMS_123456","OutId":"{{{outId}}}","SendDate":"2026-12-25 10:00:00","ReceiveDate":"2026-12-25 10:00:05","Content":"verification"}
             ]}}
            """);

    [Fact]
    public async Task Send_PostsTemplateFields_AndReturnsProviderMessageId()
    {
        await using var harness = CreateHarness();
        harness.Server.Enqueue(SuccessResponse("biz-777", "req-888"));

        var sent = await harness.Sender.SendAsync(Message(), TestContext.Current.CancellationToken);

        Assert.True(sent.IsSuccess, Why(sent));
        Assert.Equal("aliyun", sent.Value.Provider);
        Assert.Equal("biz-777", sent.Value.ProviderMessageId);
        Assert.Equal("req-888", sent.Value.RequestId);
        var request = Assert.Single(harness.Server.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Equal("SendSms", request.Headers["x-acs-action"]);
        Assert.Equal(Phone, request.Query["PhoneNumbers"]);
        Assert.Equal("Motte", request.Query["SignName"]);
        Assert.Equal("SMS_123456", request.Query["TemplateCode"]);
        Assert.Equal("idem-1", request.Query["OutId"]);
        Assert.Contains("\"code\":\"123456\"", request.Query["TemplateParam"], StringComparison.Ordinal);
        Assert.Contains("\"expire\":\"5\"", request.Query["TemplateParam"], StringComparison.Ordinal);
        Assert.DoesNotContain("access-secret", request.Target, StringComparison.Ordinal);
        Assert.DoesNotContain("access-key", request.Target, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_UsesCorrelationIdAsReference_AndOmitsAbsentOptionalFields()
    {
        await using var harness = CreateHarness();

        var withCorrelation = await harness.Sender.SendAsync(
            Message(idempotencyKey: null, correlationId: "corr-9", parameters: new Dictionary<string, string>()),
            TestContext.Current.CancellationToken);
        Assert.True(withCorrelation.IsSuccess, Why(withCorrelation));

        var bare = await harness.Sender.SendAsync(
            Message(idempotencyKey: null, correlationId: null, parameters: new Dictionary<string, string>()),
            TestContext.Current.CancellationToken);
        Assert.True(bare.IsSuccess, Why(bare));

        Assert.Equal(2, harness.Server.Requests.Count);
        Assert.Equal("corr-9", harness.Server.Requests[0].Query["OutId"]);
        Assert.False(harness.Server.Requests[0].Query.ContainsKey("TemplateParam"));
        Assert.False(harness.Server.Requests[1].Query.ContainsKey("OutId"));
        Assert.False(harness.Server.Requests[1].Query.ContainsKey("TemplateParam"));
    }

    [Theory]
    [InlineData("isv.BUSINESS_LIMIT_CONTROL", 200, MotteSmsErrorCodes.RateLimited)]
    [InlineData("isv.DAY_LIMIT_CONTROL", 200, MotteSmsErrorCodes.RateLimited)]
    [InlineData("isv.AMOUNT_NOT_ENOUGH", 200, MotteSmsErrorCodes.InsufficientBalance)]
    [InlineData("isv.OUT_OF_SERVICE", 200, MotteSmsErrorCodes.AccountUnavailable)]
    [InlineData("isv.SMS_TEMPLATE_ILLEGAL", 200, MotteSmsErrorCodes.TemplateRejected)]
    [InlineData("isv.TEMPLATE_MISSING_PARAMETERS", 400, MotteSmsErrorCodes.TemplateRejected)]
    [InlineData("isv.SMS_SIGNATURE_ILLEGAL", 200, MotteSmsErrorCodes.SignatureRejected)]
    [InlineData("isv.MOBILE_NUMBER_ILLEGAL", 400, MotteSmsErrorCodes.TargetRejected)]
    [InlineData("isv.INVALID_PARAMETERS", 400, MotteSmsErrorCodes.Rejected)]
    [InlineData("InvalidAccessKeyId.NotFound", 403, MotteSmsErrorCodes.AuthorizationFailed)]
    [InlineData("SignatureDoesNotMatch", 403, MotteSmsErrorCodes.AuthorizationFailed)]
    public async Task Send_MapsProviderResponses_WithoutRawTextOrSensitiveValues(
        string providerCode,
        int status,
        string expectedCode)
    {
        await using var harness = CreateHarness(options => options.MaxAttempts = 3);
        harness.Server.Enqueue(new FakeAliyunSmsResponse(
            status,
            $$"""{"Code":"{{providerCode}}","Message":"secret-provider-text 13800138000","RequestId":"req-x"}"""));

        var sent = await harness.Sender.SendAsync(Message(), TestContext.Current.CancellationToken);

        Assert.True(sent.IsFailure);
        Assert.Equal(expectedCode, sent.Error.Code);
        Assert.DoesNotContain("secret-provider-text", sent.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Phone, sent.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("access-secret", sent.Error.Message, StringComparison.Ordinal);
        Assert.Single(harness.Server.Requests);
    }

    [Fact]
    public async Task Send_RetriesServerErrors_WithTheSameIdempotencyReference_ThenSucceeds()
    {
        await using var harness = CreateHarness(options => options.MaxAttempts = 3);
        harness.Server.Enqueue(new FakeAliyunSmsResponse(500, """{"Code":"InternalError","Message":"boom","RequestId":"r1"}"""));
        harness.Server.Enqueue(new FakeAliyunSmsResponse(503, """{"Code":"ServiceUnavailable","Message":"down","RequestId":"r2"}"""));
        harness.Server.Enqueue(SuccessResponse("biz-999"));

        var sent = await harness.Sender.SendAsync(Message(), TestContext.Current.CancellationToken);

        Assert.True(sent.IsSuccess, Why(sent));
        Assert.Equal("biz-999", sent.Value.ProviderMessageId);
        Assert.Equal(3, harness.Server.Requests.Count);
        Assert.All(harness.Server.Requests, request => Assert.Equal("idem-1", request.Query["OutId"]));
    }

    [Fact]
    public async Task Send_RetriesTransportFailure_ThenSucceeds()
    {
        await using var harness = CreateHarness(options => options.MaxAttempts = 2);
        harness.Server.EnqueueConnectionDrop();
        harness.Server.Enqueue(SuccessResponse("biz-after-drop"));

        var sent = await harness.Sender.SendAsync(Message(), TestContext.Current.CancellationToken);

        Assert.True(sent.IsSuccess, Why(sent));
        Assert.Equal("biz-after-drop", sent.Value.ProviderMessageId);
        Assert.Equal(2, harness.Server.Requests.Count);
    }

    [Fact]
    public async Task Send_StopsAfterBoundedAttempts_WithAnExplicitUnconfirmedOutcome()
    {
        await using var harness = CreateHarness(options => options.MaxAttempts = 2);
        harness.Server.Enqueue(new FakeAliyunSmsResponse(500, """{"Code":"InternalError","Message":"secret-provider-text","RequestId":"r1"}"""));
        harness.Server.Enqueue(new FakeAliyunSmsResponse(500, """{"Code":"InternalError","Message":"secret-provider-text","RequestId":"r2"}"""));

        var sent = await harness.Sender.SendAsync(Message(), TestContext.Current.CancellationToken);

        Assert.True(sent.IsFailure);
        Assert.Equal(MotteSmsErrorCodes.ProviderUnavailable, sent.Error.Code);
        Assert.Contains("may have been sent", sent.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-provider-text", sent.Error.Message, StringComparison.Ordinal);
        Assert.Equal(2, harness.Server.Requests.Count);
    }

    [Fact]
    public async Task Send_SuccessWithoutMessageId_IsReportedUnavailable()
    {
        await using var harness = CreateHarness();
        harness.Server.Enqueue(new FakeAliyunSmsResponse(200, """{"Code":"OK","Message":"OK","RequestId":"req-no-id"}"""));

        var sent = await harness.Sender.SendAsync(Message(), TestContext.Current.CancellationToken);

        Assert.Equal(MotteSmsErrorCodes.ProviderUnavailable, sent.Error!.Code);
        Assert.Contains("no message id", sent.Error.Message, StringComparison.Ordinal);
        Assert.Single(harness.Server.Requests);
    }

    [Fact]
    public async Task Send_InvalidMessage_IsRejectedBeforeAnyProviderCall()
    {
        await using var harness = CreateHarness();

        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            (await harness.Sender.SendAsync(Message(phone: "not-a-phone"), TestContext.Current.CancellationToken)).Error!.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            (await harness.Sender.SendAsync(Message() with { TemplateCode = " " }, TestContext.Current.CancellationToken)).Error!.Code);
        Assert.Empty(harness.Server.Requests);
    }

    [Fact]
    public async Task Send_CallerCancellation_PropagatesWithoutAProviderCall()
    {
        await using var harness = CreateHarness();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await harness.Sender.SendAsync(Message(), cancellation.Token));
        Assert.Empty(harness.Server.Requests);
    }

    [Theory]
    [InlineData(1, MotteSmsDeliveryStatus.Pending)]
    [InlineData(2, MotteSmsDeliveryStatus.Failed)]
    [InlineData(3, MotteSmsDeliveryStatus.Delivered)]
    [InlineData(9, MotteSmsDeliveryStatus.Unknown)]
    public async Task Query_MapsProviderSendStatus_AndPostsReceiptFields(int sendStatus, MotteSmsDeliveryStatus expected)
    {
        await using var harness = CreateHarness();
        harness.Server.Enqueue(ReceiptResponse(sendStatus));

        var receipt = await harness.Sender.QueryAsync(new MotteSmsReceiptQuery
        {
            ProviderMessageId = "biz-123",
            PhoneNumber = Phone,
            SendDate = new DateOnly(2026, 12, 25),
        }, TestContext.Current.CancellationToken);

        Assert.True(receipt.IsSuccess, Why(receipt));
        Assert.Equal("aliyun", receipt.Value.Provider);
        Assert.Equal("biz-123", receipt.Value.ProviderMessageId);
        Assert.Equal(expected, receipt.Value.Status);
        var request = Assert.Single(harness.Server.Requests);
        Assert.Equal("QuerySendDetails", request.Headers["x-acs-action"]);
        Assert.Equal("biz-123", request.Query["BizId"]);
        Assert.Equal(Phone, request.Query["PhoneNumber"]);
        Assert.Equal("20261225", request.Query["SendDate"]);
        Assert.Equal("1", request.Query["CurrentPage"]);
        Assert.Equal("10", request.Query["PageSize"]);
    }

    [Fact]
    public async Task Query_WithoutDetails_ReturnsReceiptNotFound()
    {
        await using var harness = CreateHarness();
        harness.Server.Enqueue(new FakeAliyunSmsResponse(
            200,
            """{"Code":"OK","Message":"OK","RequestId":"req-q","TotalCount":"0","SmsSendDetailDTOs":{"SmsSendDetailDTO":[]}}"""));

        var receipt = await harness.Sender.QueryAsync(new MotteSmsReceiptQuery
        {
            ProviderMessageId = "biz-missing",
            PhoneNumber = Phone,
            SendDate = new DateOnly(2026, 12, 25),
        }, TestContext.Current.CancellationToken);

        Assert.Equal(MotteSmsErrorCodes.ReceiptNotFound, receipt.Error!.Code);
        Assert.Single(harness.Server.Requests);
    }

    [Fact]
    public async Task Query_RetriesTransientFailure_ThenReturnsReceipt()
    {
        await using var harness = CreateHarness(options => options.MaxAttempts = 2);
        harness.Server.Enqueue(new FakeAliyunSmsResponse(500, """{"Code":"InternalError","Message":"boom","RequestId":"r1"}"""));
        harness.Server.Enqueue(ReceiptResponse(3));

        var receipt = await harness.Sender.QueryAsync(new MotteSmsReceiptQuery
        {
            ProviderMessageId = "biz-123",
            PhoneNumber = Phone,
            SendDate = new DateOnly(2026, 12, 25),
        }, TestContext.Current.CancellationToken);

        Assert.True(receipt.IsSuccess, Why(receipt));
        Assert.Equal(MotteSmsDeliveryStatus.Delivered, receipt.Value.Status);
        Assert.Equal(2, harness.Server.Requests.Count);
    }

    [Fact]
    public async Task Query_MapsProviderError_WithoutRetryingBusinessRejection()
    {
        await using var harness = CreateHarness(options => options.MaxAttempts = 4);
        harness.Server.Enqueue(new FakeAliyunSmsResponse(
            200,
            """{"Code":"isv.INVALID_PARAMETERS","Message":"secret-provider-text","RequestId":"req-q"}"""));

        var receipt = await harness.Sender.QueryAsync(new MotteSmsReceiptQuery
        {
            ProviderMessageId = "biz-123",
            PhoneNumber = Phone,
            SendDate = new DateOnly(2026, 12, 25),
        }, TestContext.Current.CancellationToken);

        Assert.Equal(MotteSmsErrorCodes.Rejected, receipt.Error!.Code);
        Assert.DoesNotContain("secret-provider-text", receipt.Error.Message, StringComparison.Ordinal);
        Assert.Single(harness.Server.Requests);
    }

    [Fact]
    public async Task Query_InvalidQuery_IsRejectedBeforeAnyProviderCall()
    {
        await using var harness = CreateHarness();

        var receipt = await harness.Sender.QueryAsync(new MotteSmsReceiptQuery
        {
            ProviderMessageId = " ",
            PhoneNumber = Phone,
            SendDate = new DateOnly(2026, 12, 25),
        }, TestContext.Current.CancellationToken);

        Assert.Equal(MotteSmsErrorCodes.InvalidQuery, receipt.Error!.Code);
        Assert.Empty(harness.Server.Requests);
    }

    [Fact]
    public async Task Probe_SkipsWhenNoPhoneConfigured_AndFailsWithoutLeakingWhenConfigured()
    {
        await using var harness = CreateHarness();
        var probe = new MotteAliyunSmsProbe(
            OptionsFactory.Create(harness.Options),
            harness.Factory,
            TimeProvider.System);

        Assert.Equal("sms-aliyun", probe.Name);
        Assert.True((await probe.CheckAsync(TestContext.Current.CancellationToken)).IsSuccess);
        Assert.Empty(harness.Server.Requests);

        var configured = BaseOptions(options => options.ProbePhoneNumber = Phone);
        await using var configuredHarness = CreateHarness(options => options.ProbePhoneNumber = Phone);
        var configuredProbe = new MotteAliyunSmsProbe(
            OptionsFactory.Create(configured),
            configuredHarness.Factory,
            TimeProvider.System);
        configuredHarness.Server.Enqueue(new FakeAliyunSmsResponse(500, """{"Code":"InternalError","Message":"secret-provider-text"}"""));

        var failed = await configuredProbe.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Health.AliyunSmsUnavailable", failed.Error!.Code);
        Assert.DoesNotContain("secret-provider-text", failed.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Phone, failed.Error.Message, StringComparison.Ordinal);
        Assert.Single(configuredHarness.Server.Requests);
        Assert.Equal("QuerySendDetails", configuredHarness.Server.Requests[0].Headers["x-acs-action"]);
        Assert.Equal(Phone, configuredHarness.Server.Requests[0].Query["PhoneNumber"]);
    }

    [Fact]
    public async Task Probe_SucceedsWhenReceiptQueryAnswersOk()
    {
        await using var harness = CreateHarness(options => options.ProbePhoneNumber = Phone);
        harness.Server.Enqueue(new FakeAliyunSmsResponse(
            200,
            """{"Code":"OK","Message":"OK","RequestId":"req-p","TotalCount":"0"}"""));

        var clock = new TestTimeProvider(new DateTimeOffset(2026, 12, 25, 1, 0, 0, TimeSpan.Zero));
        var probe = new MotteAliyunSmsProbe(
            OptionsFactory.Create(harness.Options),
            harness.Factory,
            clock);

        Assert.True((await probe.CheckAsync(TestContext.Current.CancellationToken)).IsSuccess);
        var request = Assert.Single(harness.Server.Requests);
        Assert.Equal("20261224", request.Query["SendDate"]);
    }

    [Fact]
    public void Options_RejectIncompleteOrMalformedSettings()
    {
        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions().Validate());

        var valid = new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
        };
        valid.Validate();

        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions
        {
            Endpoint = "http://dysmsapi.aliyuncs.com",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions
        {
            Endpoint = "https://dysmsapi.aliyuncs.com/path",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions
        {
            Endpoint = "https://user:pass@dysmsapi.aliyuncs.com",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions
        {
            Endpoint = " ",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions
        {
            AccessKeySecret = "sk",
            SignName = "Motte",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            SignName = "Motte",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
            ReadTimeoutMilliseconds = 99,
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
            ConnectTimeoutMilliseconds = 120001,
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
            MaxAttempts = 0,
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
            MaxAttempts = 6,
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
            RetryBackoffMilliseconds = -1,
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
            RetryBackoffMilliseconds = 10001,
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunSmsOptions
        {
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
            ProbePhoneNumber = "not-a-phone",
        }.Validate());

        new MotteAliyunSmsOptions
        {
            Endpoint = "https://dysmsapi.aliyuncs.com/",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            SignName = "Motte",
            ProbePhoneNumber = "+8613800138000",
        }.Validate();
    }

    [Fact]
    public async Task Module_BindsOptions_RegistersSenderAndProbe_AndCachesTheDefaultClient()
    {
        await using var server = new FakeAliyunSmsServer();
        var factory = new LocalAliyunSmsClientFactory(server.Port);
        server.Enqueue(new FakeAliyunSmsResponse(200, """{"Code":"OK","Message":"OK","RequestId":"req-p","TotalCount":"0"}"""));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:Sms:Aliyun:Endpoint"] = "https://dysmsapi.aliyuncs.com/",
                ["Motte:Sms:Aliyun:AccessKeyId"] = "access-key",
                ["Motte:Sms:Aliyun:AccessKeySecret"] = "access-secret",
                ["Motte:Sms:Aliyun:SignName"] = "Motte",
                ["Motte:Sms:Aliyun:MaxAttempts"] = "2",
                ["Motte:Sms:Aliyun:RetryBackoffMilliseconds"] = "0",
                ["Motte:Sms:Aliyun:ProbePhoneNumber"] = Phone,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IMotteAliyunSmsClientFactory>(factory);
        services.AddMotteApplication<SmsAliyunHostModule>(configuration);

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var bound = provider.GetRequiredService<IOptions<MotteAliyunSmsOptions>>().Value;
        Assert.Equal("https://dysmsapi.aliyuncs.com/", bound.Endpoint);
        Assert.Equal(2, bound.MaxAttempts);

        var sender = provider.GetRequiredService<IMotteSmsSender>();
        Assert.IsType<MotteAliyunSmsSender>(sender);
        Assert.Equal("aliyun", sender.Name);
        Assert.Equal("aliyun", provider.GetServices<IMotteSmsSender>().Single().Name);

        var probe = provider.GetServices<IMotteDependencyProbe>().Single(static candidate => candidate.Name == "sms-aliyun");
        Assert.True((await probe.CheckAsync(TestContext.Current.CancellationToken)).IsSuccess);
        Assert.Single(server.Requests);
    }

    [Fact]
    public void DefaultFactory_CachesOneClient_WithoutMakingANetworkCall()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:Sms:Aliyun:Endpoint"] = "https://dysmsapi.aliyuncs.com/",
                ["Motte:Sms:Aliyun:AccessKeyId"] = "access-key",
                ["Motte:Sms:Aliyun:AccessKeySecret"] = "access-secret",
                ["Motte:Sms:Aliyun:SignName"] = "Motte",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<SmsAliyunHostModule>(configuration);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var factory = provider.GetRequiredService<IMotteAliyunSmsClientFactory>();
        Assert.Same(factory.Create(), factory.Create());
    }

    static string Why<T>(MotteResult<T> result) where T : notnull
        => result.IsFailure ? result.Error.Message : string.Empty;
}

[DependsOn(typeof(MotteSmsAliyunModule))]
sealed class SmsAliyunHostModule : MotteModule;

sealed class SmsHarness(
    FakeAliyunSmsServer server,
    LocalAliyunSmsClientFactory factory,
    MotteAliyunSmsSender sender,
    MotteAliyunSmsOptions options) : IAsyncDisposable
{
    public FakeAliyunSmsServer Server { get; } = server;

    public LocalAliyunSmsClientFactory Factory { get; } = factory;

    public MotteAliyunSmsSender Sender { get; } = sender;

    public MotteAliyunSmsOptions Options { get; } = options;

    public ValueTask DisposeAsync() => Server.DisposeAsync();
}

sealed class LocalAliyunSmsClientFactory : IMotteAliyunSmsClientFactory
{
    readonly Client _client;

    public LocalAliyunSmsClientFactory(int port)
    {
        _client = new Client(new Config
        {
            AccessKeyId = "test-ak",
            AccessKeySecret = "test-sk",
            Endpoint = $"127.0.0.1:{port}",
            Protocol = "http",
            ReadTimeout = 5000,
            ConnectTimeout = 5000,
            EnableUsageDataCollection = false,
        });
    }

    public Client Create() => _client;
}

sealed record FakeAliyunSmsResponse(int Status, string Body);

sealed record CapturedSmsRequest(
    string Method,
    string Target,
    IReadOnlyDictionary<string, string> Query,
    IReadOnlyDictionary<string, string> Headers);

sealed class FakeAliyunSmsServer : IAsyncDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _cancellation = new();
    readonly ConcurrentQueue<FakeAliyunSmsResponse?> _responses = new();
    readonly List<CapturedSmsRequest> _requests = [];
    readonly Lock _gate = new();
    readonly Task _acceptLoop;

    public FakeAliyunSmsServer()
    {
        _listener.Start();
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public IReadOnlyList<CapturedSmsRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return _requests.ToArray();
            }
        }
    }

    public void Enqueue(FakeAliyunSmsResponse response) => _responses.Enqueue(response);

    public void EnqueueConnectionDrop() => _responses.Enqueue(null);

    async Task AcceptLoopAsync()
    {
        while (!_cancellation.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cancellation.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleAsync(client));
        }
    }

    async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream();
                var request = await ReadRequestAsync(stream, _cancellation.Token);
                if (request is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _requests.Add(request);
                }

                if (!_responses.TryDequeue(out var response))
                {
                    response = new FakeAliyunSmsResponse(
                        200,
                        """{"Code":"OK","Message":"OK","BizId":"biz-default","RequestId":"req-default"}""");
                }

                if (response is null)
                {
                    client.Client.LingerState = new LingerOption(true, 0);
                    client.Client.Close();
                    return;
                }

                var body = Encoding.UTF8.GetBytes(response.Body);
                var reason = response.Status switch
                {
                    200 => "OK",
                    400 => "Bad Request",
                    403 => "Forbidden",
                    429 => "Too Many Requests",
                    500 => "Internal Server Error",
                    _ => "Service Unavailable",
                };
                var head = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {response.Status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(head, _cancellation.Token);
                await stream.WriteAsync(body, _cancellation.Token);
                await stream.FlushAsync(_cancellation.Token);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
            {
                // The client disconnected or the test finished; nothing useful to answer.
            }
        }
    }

    static async Task<CapturedSmsRequest?> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[2048];
        var headerEnd = -1;
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
            var bytes = buffer.GetBuffer();
            headerEnd = IndexOfHeaderEnd(bytes, checked((int)buffer.Length));
            if (headerEnd >= 0)
            {
                break;
            }

            if (buffer.Length > 64 * 1024)
            {
                return null;
            }
        }

        var text = Encoding.ASCII.GetString(buffer.GetBuffer(), 0, headerEnd);
        var lines = text.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0)
        {
            return null;
        }

        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2)
        {
            return null;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; index < lines.Length; index++)
        {
            var separator = lines[index].IndexOf(':');
            if (separator > 0)
            {
                headers[lines[index][..separator].Trim()] = lines[index][(separator + 1)..].Trim();
            }
        }

        return new CapturedSmsRequest(requestLine[0], requestLine[1], ParseQuery(requestLine[1]), headers);
    }

    static int IndexOfHeaderEnd(byte[] bytes, int length)
    {
        for (var index = 0; index <= length - 4; index++)
        {
            if (bytes[index] == '\r' && bytes[index + 1] == '\n'
                && bytes[index + 2] == '\r' && bytes[index + 3] == '\n')
            {
                return index;
            }
        }

        return -1;
    }

    static Dictionary<string, string> ParseQuery(string target)
    {
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        var marker = target.IndexOf('?');
        if (marker < 0 || marker == target.Length - 1)
        {
            return query;
        }

        foreach (var pair in target[(marker + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var name = WebUtility.UrlDecode(separator < 0 ? pair : pair[..separator]);
            var value = separator < 0 ? string.Empty : WebUtility.UrlDecode(pair[(separator + 1)..]);
            query[name] = value;
        }

        return query;
    }

    public async ValueTask DisposeAsync()
    {
        _cancellation.Cancel();
        _listener.Stop();
        try
        {
            await _acceptLoop;
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Expected while the listener shuts down.
        }

        _cancellation.Dispose();
    }
}
