using System.Net;
using System.Reflection;
using System.Text;
using Aliyun.OSS;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Motte.BlobStoring;
using Motte.BlobStoring.Aliyun;
using Motte.Health;
using Motte.Modularity;
using Motte.Results;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the Aliyun OSS provider over the real OSS SDK contracts: key safety, bucket rules, streamed uploads,
/// presigned reads and readiness, without needing a live OSS account.
/// </summary>
/// <remarks>
/// The live tests skip unless an OSS endpoint, bucket and credentials are supplied through environment
/// variables or a local ignored file; STS temporary credentials are likewise unverified without a target.
/// </remarks>
public sealed class MotteBlobStoringAliyunTests
{
    const string Key = "docs/2026/12/abc/file.txt";

    static (MotteAliyunBlobProvider Provider, FakeOssProxy Oss, FakeOssHttpServer Http) CreateProvider(
        Action<MotteAliyunBlobOptions>? configure = null)
    {
        var options = new MotteAliyunBlobOptions
        {
            Endpoint = "https://oss-cn-hangzhou.aliyuncs.com",
            AccessKeyId = "access-key",
            AccessKeySecret = "access-secret",
        };
        configure?.Invoke(options);
        var proxy = DispatchProxy.Create<IOss, FakeOssProxy>();
        var oss = (FakeOssProxy)(object)proxy;
        var httpServer = new FakeOssHttpServer(oss);
        var http = new HttpClient(httpServer) { Timeout = TimeSpan.FromSeconds(5) };
        var provider = new MotteAliyunBlobProvider(
            OptionsFactory.Create(options),
            new FakeOssFactory(oss),
            new AliyunFixedHttpClientFactory(http));
        return (provider, oss, httpServer);
    }

    [Fact]
    public async Task WriteOpenDelete_RoundTripsThroughTheOssClient()
    {
        var (provider, oss, _) = CreateProvider();
        var payload = Encoding.UTF8.GetBytes("hello oss");
        var token = TestContext.Current.CancellationToken;

        var written = await provider.WriteAsync("docs", Key, new MemoryStream(payload), payload.Length, token);

        Assert.True(written.IsSuccess, Why(written));
        Assert.Equal(payload.Length, written.Value.Length);
        Assert.Equal(payload, oss.Objects[$"docs/{Key}"]);

        var opened = await provider.OpenAsync("docs", Key, token);
        Assert.True(opened.IsSuccess, Why(opened));
        await using (var stream = opened.Value)
        {
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, token);
            Assert.Equal(payload, memory.ToArray());
        }

        Assert.True((await provider.DeleteAsync("docs", Key, token)).IsSuccess);
        Assert.False(oss.Objects.ContainsKey($"docs/{Key}"));
        Assert.Equal(MotteBlobErrorCodes.NotFound, (await provider.OpenAsync("docs", Key, token)).Error.Code);
        Assert.True((await provider.DeleteAsync("docs", Key, token)).IsSuccess);
    }

    [Fact]
    public async Task ConfiguredBucket_IsSharedByEveryContainer_AndTheKeyKeepsItsContainerSegment()
    {
        var (provider, oss, _) = CreateProvider(options => options.BucketName = "shared-bucket");
        oss.Buckets.Add("shared-bucket");
        var payload = new byte[64];

        var written = await provider.WriteAsync("docs", Key, new MemoryStream(payload), payload.Length, TestContext.Current.CancellationToken);

        Assert.True(written.IsSuccess, Why(written));
        Assert.True(oss.Objects.ContainsKey($"shared-bucket/{Key}"));
        Assert.Contains(oss.Calls, static call => call == $"PUT shared-bucket/{Key}");
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("docs.bucket")]
    [InlineData("docs-")]
    [InlineData("docs--bucket")]
    public async Task ContainerThatCannotBeAnOssBucketName_IsRejectedBeforeAnyCall(string container)
    {
        var (provider, oss, _) = CreateProvider();
        var token = TestContext.Current.CancellationToken;

        var written = await provider.WriteAsync(container, Key, new MemoryStream([1, 2, 3]), 3, token);

        Assert.Equal(MotteBlobErrorCodes.InvalidContainer, written.Error.Code);
        Assert.Equal(MotteBlobErrorCodes.InvalidContainer, (await provider.DeleteAsync(container, Key, token)).Error.Code);
        Assert.Empty(oss.Calls);
    }

    [Fact]
    public async Task CreateBucketIfNotExists_CreatesOnlyWhenTheBucketIsMissing()
    {
        var (provider, oss, _) = CreateProvider(options => options.CreateBucketIfNotExists = true);
        oss.Buckets.Clear();

        var written = await provider.WriteAsync("docs", Key, new MemoryStream([1, 2, 3]), 3, TestContext.Current.CancellationToken);

        Assert.True(written.IsSuccess, Why(written));
        Assert.Contains("docs", oss.Buckets);
        Assert.Contains("CREATE docs", oss.Calls);
    }

    [Fact]
    public async Task UnsafeKey_IsRejectedBeforeAnyCall()
    {
        var (provider, oss, _) = CreateProvider();
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(MotteBlobErrorCodes.InvalidKey,
            (await provider.WriteAsync("docs", "../escape", new MemoryStream([1]), 1, token)).Error.Code);
        Assert.Equal(MotteBlobErrorCodes.InvalidKey, (await provider.DeleteAsync("docs", "../escape", token)).Error.Code);
        Assert.Equal(MotteBlobErrorCodes.InvalidKey,
            (await provider.CreateReadAccessAsync("docs", "../escape", TimeSpan.FromMinutes(1), token)).Error.Code);
        Assert.Equal(MotteBlobErrorCodes.NotFound, (await provider.OpenAsync("docs", "../escape", token)).Error.Code);
        Assert.Empty(oss.Calls);
    }

    [Fact]
    public async Task SignedRead_UsesRequestedLifetime_AndRefusesBeyondTheCeiling()
    {
        var (provider, oss, _) = CreateProvider();
        var token = TestContext.Current.CancellationToken;
        var before = DateTime.UtcNow;

        var signed = await provider.CreateReadAccessAsync("docs", Key, TimeSpan.FromMinutes(5), token);

        Assert.True(signed.IsSuccess, Why(signed));
        Assert.Contains($"docs/{Key}", signed.Value, StringComparison.Ordinal);
        Assert.NotNull(oss.LastExpiry);
        Assert.InRange(oss.LastExpiry!.Value, before.AddMinutes(4.5), DateTime.UtcNow.AddMinutes(5.5));
        Assert.Equal(MotteBlobErrorCodes.Unsupported,
            (await provider.CreateReadAccessAsync("docs", Key, TimeSpan.FromDays(8), token)).Error.Code);
        Assert.Equal(MotteBlobErrorCodes.Unsupported,
            (await provider.CreateReadAccessAsync("docs", Key, TimeSpan.Zero, token)).Error.Code);
    }

    [Fact]
    public async Task ProviderFailure_IsReportedUnavailable_AndPreservesSizeLimitAndCancellation()
    {
        var (provider, oss, _) = CreateProvider();
        oss.FailPuts = true;

        var failed = await provider.WriteAsync("docs", Key, new MemoryStream([1, 2, 3]), 3, TestContext.Current.CancellationToken);
        Assert.Equal(MotteBlobErrorCodes.ProviderUnavailable, failed.Error!.Code);
        Assert.DoesNotContain("access-secret", Why(failed), StringComparison.OrdinalIgnoreCase);

        oss.FailPuts = false;
        var limited = new MotteBlobDigestingStream(new MemoryStream(new byte[16]), maxBytes: 4);
        Assert.Throws<MotteBlobSizeExceededException>(() =>
            provider.WriteAsync("docs", Key, limited, 16, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult());

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            provider.WriteAsync("docs", Key, new MemoryStream([1]), 1, cancellation.Token).AsTask().GetAwaiter().GetResult());
    }

    [Fact]
    public async Task MissingObject_IsNotFound_AndPresignedReadFailureIsUnavailable()
    {
        var (provider, oss, http) = CreateProvider();
        oss.Buckets.Add("docs");
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(MotteBlobErrorCodes.NotFound, (await provider.OpenAsync("docs", Key, token)).Error!.Code);

        oss.Objects[$"docs/{Key}"] = Encoding.UTF8.GetBytes("present");
        http.FailGets = true;
        Assert.Equal(MotteBlobErrorCodes.ProviderUnavailable, (await provider.OpenAsync("docs", Key, token)).Error!.Code);
    }

    [Fact]
    public async Task Probe_ReportsTheConfiguredBucketReadyOrUnavailable_WithoutLeakingTheEndpoint()
    {
        var options = new MotteAliyunBlobOptions
        {
            Endpoint = "https://oss-cn-hangzhou.aliyuncs.com",
            AccessKeyId = "access-key",
            AccessKeySecret = "access-secret",
            BucketName = "docs",
        };
        var proxy = DispatchProxy.Create<IOss, FakeOssProxy>();
        var oss = (FakeOssProxy)(object)proxy;
        var probe = new MotteAliyunBlobProbe(
            OptionsFactory.Create(options),
            OptionsFactory.Create(new MotteBlobStoringOptions()),
            new FakeOssFactory(oss));

        Assert.True((await probe.CheckAsync(TestContext.Current.CancellationToken)).IsSuccess);
        Assert.Equal("blob-aliyun", probe.Name);

        oss.FailBucketCheck = true;
        var failed = await probe.CheckAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Health.AliyunOssUnavailable", failed.Error!.Code);
        Assert.DoesNotContain("aliyuncs.com", failed.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Options_RejectIncompleteOrMalformedSettings()
    {
        Assert.Throws<ArgumentException>(() => new MotteAliyunBlobOptions().Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunBlobOptions
        {
            Endpoint = "ftp://oss.example",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunBlobOptions
        {
            Endpoint = "oss.example",
            AccessKeySecret = "sk",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunBlobOptions
        {
            Endpoint = "oss.example",
            AccessKeyId = "ak",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunBlobOptions
        {
            Endpoint = "oss.example",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            BucketName = "Bad.Bucket",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunBlobOptions
        {
            Endpoint = "img.example.com",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            UseCname = true,
            CreateBucketIfNotExists = true,
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteAliyunBlobOptions
        {
            Endpoint = "img.example.com",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            UseCname = true,
        }.Validate());
    }

    [Fact]
    public void StsOptions_RequireRoleFields_AndAValidDuration()
    {
        var baseOptions = new MotteAliyunBlobOptions
        {
            Endpoint = "oss.example",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
            UseSecurityTokenService = true,
            RegionId = "cn-hangzhou",
        };

        Assert.Throws<ArgumentException>(() => baseOptions.Validate());

        baseOptions.RoleArn = "acs:ram::1:role/blob";
        Assert.Throws<ArgumentException>(() => baseOptions.Validate());

        baseOptions.RoleSessionName = "motte";
        baseOptions.DurationSeconds = 899;
        Assert.Throws<ArgumentOutOfRangeException>(() => baseOptions.Validate());

        baseOptions.DurationSeconds = 3601;
        Assert.Throws<ArgumentOutOfRangeException>(() => baseOptions.Validate());

        baseOptions.DurationSeconds = 900;
        baseOptions.Validate();
    }

    [Fact]
    public void StaticFactory_CachesTheClient_WithoutNetworkAccess()
    {
        var options = new MotteAliyunBlobOptions
        {
            Endpoint = "oss.example",
            AccessKeyId = "ak",
            AccessKeySecret = "sk",
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<AliyunHostModule>(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Motte:BlobStoring:DefaultProvider"] = "aliyun",
                    ["Motte:BlobStoring:Containers:0:Name"] = "docs",
                    ["Motte:BlobStoring:Aliyun:Endpoint"] = options.Endpoint,
                    ["Motte:BlobStoring:Aliyun:AccessKeyId"] = options.AccessKeyId,
                    ["Motte:BlobStoring:Aliyun:AccessKeySecret"] = options.AccessKeySecret,
                })
                .Build());

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var factory = provider.GetRequiredService<IMotteAliyunOssClientFactory>();
        Assert.Same(factory.Create(), factory.Create());
        var signed = factory.Create().GeneratePresignedUri("docs", Key, DateTime.UtcNow.AddMinutes(1));
        Assert.StartsWith("https://docs.oss.example/", signed.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void StaticFactory_WithCname_UsesCustomHostWithoutBucketPrefix()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<AliyunHostModule>(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Motte:BlobStoring:DefaultProvider"] = "aliyun",
                    ["Motte:BlobStoring:Containers:0:Name"] = "docs",
                    ["Motte:BlobStoring:Aliyun:Endpoint"] = "img.example.com",
                    ["Motte:BlobStoring:Aliyun:UseCname"] = "true",
                    ["Motte:BlobStoring:Aliyun:AccessKeyId"] = "ak",
                    ["Motte:BlobStoring:Aliyun:AccessKeySecret"] = "sk",
                    ["Motte:BlobStoring:Aliyun:BucketName"] = "docs",
                })
                .Build());

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var factory = provider.GetRequiredService<IMotteAliyunOssClientFactory>();
        var signed = factory.Create().GeneratePresignedUri("docs", Key, DateTime.UtcNow.AddMinutes(1));

        Assert.Equal("https", signed.Scheme);
        Assert.Equal("img.example.com", signed.Host);
        Assert.StartsWith("/docs/2026/", signed.AbsolutePath, StringComparison.Ordinal);
        Assert.True(provider.GetRequiredService<IOptions<MotteAliyunBlobOptions>>().Value.UseCname);
    }

    [Fact]
    public async Task LiveAliyunOss_RoundTripsAndPresigns()
    {
        var target = LiveBlobTargets.AliyunOss();
        if (target is null)
        {
            LiveBlobTargets.SkipUnlessAliyunOss(target);
            return;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:BlobStoring:DefaultProvider"] = "aliyun",
                ["Motte:BlobStoring:Containers:0:Name"] = "motte-it",
                ["Motte:BlobStoring:Aliyun:Endpoint"] = target.Endpoint,
                ["Motte:BlobStoring:Aliyun:AccessKeyId"] = target.AccessKeyId,
                ["Motte:BlobStoring:Aliyun:AccessKeySecret"] = target.AccessKeySecret,
                ["Motte:BlobStoring:Aliyun:BucketName"] = target.Bucket,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<AliyunHostModule>(configuration);
        await using var container = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var provider = container.GetServices<IMotteBlobProvider>().Single(static candidate => candidate.Name == "aliyun");
        var probe = container.GetServices<IMotteDependencyProbe>().Single(static candidate => candidate.Name == "blob-aliyun");
        var token = TestContext.Current.CancellationToken;
        if ((await probe.CheckAsync(token)).IsFailure)
        {
            Assert.Skip("阿里云 OSS 活靶不可用或桶不存在，跳过 provider 实测。");
            return;
        }

        var payload = new byte[1024 * 1024 + 37];
        new Random(13).NextBytes(payload);
        var key = $"motte-it/{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}/probe.bin";
        try
        {
            var written = await provider.WriteAsync("motte-it", key, new MemoryStream(payload), payload.Length, token);
            Assert.True(written.IsSuccess, Why(written));
            Assert.Equal(payload.Length, written.Value.Length);

            var opened = await provider.OpenAsync("motte-it", key, token);
            Assert.True(opened.IsSuccess, Why(opened));
            await using (var stream = opened.Value)
            {
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory, token);
                Assert.Equal(payload.Length, memory.Length);
                Assert.Equal(payload, memory.ToArray());
            }

            var signed = await provider.CreateReadAccessAsync("motte-it", key, TimeSpan.FromMinutes(2), token);
            Assert.True(signed.IsSuccess, Why(signed));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var downloaded = await http.GetByteArrayAsync(signed.Value, token);
            Assert.Equal(payload, downloaded);
        }
        finally
        {
            await provider.DeleteAsync("motte-it", key, CancellationToken.None);
        }
    }

    [Fact]
    public async Task Module_BindsOptions_AndRegistersProviderAndProbe()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:BlobStoring:DefaultProvider"] = "aliyun",
                ["Motte:BlobStoring:Containers:0:Name"] = "docs",
                ["Motte:BlobStoring:Aliyun:Endpoint"] = "https://oss-cn-hangzhou.aliyuncs.com",
                ["Motte:BlobStoring:Aliyun:AccessKeyId"] = "access-key",
                ["Motte:BlobStoring:Aliyun:AccessKeySecret"] = "access-secret",
                ["Motte:BlobStoring:Aliyun:BucketName"] = "docs",
            })
            .Build();
        var proxy = DispatchProxy.Create<IOss, FakeOssProxy>();
        var oss = (FakeOssProxy)(object)proxy;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IMotteAliyunOssClientFactory>(new FakeOssFactory(oss));
        services.AddMotteApplication<AliyunHostModule>(configuration);

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var bound = provider.GetRequiredService<IOptions<MotteAliyunBlobOptions>>().Value;
        Assert.Equal("docs", bound.BucketName);
        Assert.Contains(provider.GetServices<IMotteBlobProvider>(), static candidate => candidate.Name == "aliyun");
        Assert.Contains(provider.GetServices<IMotteDependencyProbe>(), static candidate => candidate.Name == "blob-aliyun");
        var probe = provider.GetServices<IMotteDependencyProbe>().Single(static candidate => candidate.Name == "blob-aliyun");
        Assert.True((await probe.CheckAsync(TestContext.Current.CancellationToken)).IsSuccess);
    }

    static string Why<T>(MotteResult<T> result) where T : notnull
        => result.IsFailure ? result.Error.Message : string.Empty;
}

[DependsOn(typeof(MotteBlobStoringAliyunModule))]
sealed class AliyunHostModule : MotteModule;

sealed class AliyunFixedHttpClientFactory(HttpClient client) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => client;
}

sealed class FakeOssFactory : IMotteAliyunOssClientFactory
{
    readonly IOss _client;

    public FakeOssFactory(FakeOssProxy proxy)
    {
        _client = (IOss)(object)proxy;
    }

    public IOss Create() => _client;
}

public class FakeOssProxy : DispatchProxy
{
    public Dictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Buckets { get; } = new(StringComparer.Ordinal) { "docs" };

    public List<string> Calls { get; } = [];

    public DateTime? LastExpiry { get; private set; }

    public bool FailPuts { get; set; }

    public bool FailBucketCheck { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod!.Name;
        switch (name)
        {
            case "DoesBucketExist":
                if (FailBucketCheck)
                {
                    throw new InvalidOperationException("The endpoint https://oss-cn-hangzhou.aliyuncs.com refused the probe.");
                }

                return Buckets.Contains((string)args![0]!);
            case "CreateBucket":
                Buckets.Add((string)args![0]!);
                Calls.Add($"CREATE {args[0]}");
                return null;
            case "DoesObjectExist":
                return Objects.ContainsKey($"{args![0]}/{args[1]}");
            case "PutObject":
            {
                if (FailPuts)
                {
                    throw new InvalidOperationException("put failed");
                }

                var request = (PutObjectRequest)args![0]!;
                using var memory = new MemoryStream();
                request.Content!.CopyTo(memory);
                Objects[$"{request.BucketName}/{request.Key}"] = memory.ToArray();
                Calls.Add($"PUT {request.BucketName}/{request.Key}");
                return null;
            }
            case "DeleteObject":
                Objects.Remove($"{args![0]}/{args[1]}");
                Calls.Add($"DELETE {args[0]}/{args[1]}");
                return null;
            case "GeneratePresignedUri":
                return Sign(args!);
            default:
                throw new NotSupportedException($"The Aliyun provider unexpectedly called IOss.{name}.");
        }
    }

    Uri Sign(object?[] args)
    {
        var bucket = (string)args[0]!;
        var key = (string)args[1]!;
        var expiry = (DateTime)args[2]!;
        LastExpiry = expiry;
        Calls.Add($"SIGN {bucket}/{key}");
        return new Uri($"http://oss.fake/{bucket}/{key}?expires={expiry.ToUniversalTime():O}");
    }
}

sealed class FakeOssHttpServer(FakeOssProxy oss) : HttpMessageHandler
{
    public bool FailGets { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (FailGets)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        var path = request.RequestUri!.AbsolutePath.Trim('/');
        var slash = path.IndexOf('/');
        var bucket = slash < 0 ? path : path[..slash];
        var key = slash < 0 ? string.Empty : path[(slash + 1)..];
        var response = oss.Objects.TryGetValue($"{bucket}/{key}", out var data)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
        return Task.FromResult(response);
    }
}
