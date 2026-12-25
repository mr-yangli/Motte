using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Minio;
using Motte.BlobStoring;
using Motte.BlobStoring.Minio;
using Motte.Health;
using Motte.Modularity;
using Motte.Results;
using Xunit;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the MinIO provider against the real MinIO SDK over a fake S3 wire: key safety, bucket resolution,
/// byte counting, presigned read URLs and error mapping, with no live server required.
/// </summary>
/// <remarks>
/// Tests that need a real MinIO server (private buckets, multipart boundaries, server-side signature checks)
/// live in this class too and skip when no target is configured.
/// </remarks>
public sealed class MotteBlobStoringMinioTests
{
    const string Key = "docs/2026/12/abc/file.txt";

    static (MotteMinioBlobProvider Provider, FakeMinioServer Server) CreateProvider(
        Action<MotteMinioBlobOptions>? configure = null)
    {
        var options = new MotteMinioBlobOptions
        {
            Endpoint = "127.0.0.1:9000",
            AccessKey = "access",
            SecretKey = "secret",
            Region = "us-east-1",
        };
        configure?.Invoke(options);
        var server = new FakeMinioServer();
        var http = new HttpClient(server) { Timeout = TimeSpan.FromSeconds(5) };
        var provider = new MotteMinioBlobProvider(
            OptionsFactory.Create(options),
            new TestMinioClientFactory(options, server),
            new FixedHttpClientFactory(http));
        return (provider, server);
    }

    [Fact]
    public async Task WriteOpenDelete_RoundTripsThroughTheMinioSdk()
    {
        var (provider, server) = CreateProvider();
        var payload = Encoding.UTF8.GetBytes("hello minio");
        var token = TestContext.Current.CancellationToken;

        var written = await provider.WriteAsync("docs", Key, new MemoryStream(payload), payload.Length, token);

        Assert.True(written.IsSuccess, Why(written));
        Assert.Equal(payload.Length, written.Value.Length);
        Assert.Equal(payload, server.Objects[$"docs/{Key}"]);
        Assert.Contains(server.Requests, static request => request.StartsWith("PUT /docs/", StringComparison.Ordinal));

        var opened = await provider.OpenAsync("docs", Key, token);
        Assert.True(opened.IsSuccess, Why(opened));
        await using (var stream = opened.Value)
        {
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, token);
            Assert.Equal(payload, memory.ToArray());
        }

        Assert.True((await provider.DeleteAsync("docs", Key, token)).IsSuccess);
        Assert.False(server.Objects.ContainsKey($"docs/{Key}"));
        Assert.Equal(MotteBlobErrorCodes.NotFound, (await provider.OpenAsync("docs", Key, token)).Error.Code);
        Assert.True((await provider.DeleteAsync("docs", Key, token)).IsSuccess);
    }

    [Fact]
    public async Task ConfiguredBucket_IsSharedByEveryContainer_AndTheKeyKeepsItsContainerSegment()
    {
        var (provider, server) = CreateProvider(options => options.BucketName = "shared-bucket");
        server.Buckets.Add("shared-bucket");
        var payload = new byte[128];
        new Random(3).NextBytes(payload);

        var written = await provider.WriteAsync("docs", Key, new MemoryStream(payload), payload.Length, TestContext.Current.CancellationToken);

        Assert.True(written.IsSuccess, Why(written));
        Assert.True(server.Objects.ContainsKey($"shared-bucket/{Key}"));
        Assert.Contains(server.Requests, static request => request.StartsWith("PUT /shared-bucket/", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Requests, static request => request.StartsWith("PUT /docs/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("docs.")]
    [InlineData("docs-")]
    [InlineData("192.168.1.1")]
    public async Task ContainerThatCannotBeABucketName_IsRejectedBeforeAnyRequest(string container)
    {
        var (provider, server) = CreateProvider();
        var token = TestContext.Current.CancellationToken;

        var written = await provider.WriteAsync(container, Key, new MemoryStream([1, 2, 3]), 3, token);

        Assert.Equal(MotteBlobErrorCodes.InvalidContainer, written.Error.Code);
        Assert.Equal(MotteBlobErrorCodes.InvalidContainer, (await provider.DeleteAsync(container, Key, token)).Error.Code);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task CreateBucketIfNotExists_CreatesOnlyWhenTheBucketIsMissing()
    {
        var (provider, server) = CreateProvider(options => options.CreateBucketIfNotExists = true);
        server.Buckets.Clear();

        var written = await provider.WriteAsync("docs", Key, new MemoryStream([1, 2, 3]), 3, TestContext.Current.CancellationToken);

        Assert.True(written.IsSuccess, Why(written));
        Assert.Contains("docs", server.Buckets);
        Assert.Contains(server.Requests, static request => request.StartsWith("PUT /docs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnsafeKey_IsRejectedBeforeAnyRequest()
    {
        var (provider, server) = CreateProvider();
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(MotteBlobErrorCodes.InvalidKey,
            (await provider.WriteAsync("docs", "../escape", new MemoryStream([1]), 1, token)).Error.Code);
        Assert.Equal(MotteBlobErrorCodes.InvalidKey, (await provider.DeleteAsync("docs", "../escape", token)).Error.Code);
        Assert.Equal(MotteBlobErrorCodes.InvalidKey,
            (await provider.CreateReadAccessAsync("docs", "../escape", TimeSpan.FromMinutes(1), token)).Error.Code);
        Assert.Equal(MotteBlobErrorCodes.NotFound, (await provider.OpenAsync("docs", "../escape", token)).Error.Code);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task SignedRead_UsesRequestedLifetime_AndRefusesBeyondTheCeiling()
    {
        var (provider, server) = CreateProvider();
        var token = TestContext.Current.CancellationToken;

        var signed = await provider.CreateReadAccessAsync("docs", Key, TimeSpan.FromMinutes(5), token);

        Assert.True(signed.IsSuccess, Why(signed));
        Assert.Contains("X-Amz-Expires=300", signed.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Key, Uri.UnescapeDataString(signed.Value), StringComparison.Ordinal);
        Assert.Equal(MotteBlobErrorCodes.Unsupported,
            (await provider.CreateReadAccessAsync("docs", Key, TimeSpan.FromDays(8), token)).Error.Code);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task ProviderFailure_IsReportedUnavailable_AndDoesNotLeakCredentials()
    {
        var (provider, server) = CreateProvider();
        server.FailPuts = true;

        var written = await provider.WriteAsync("docs", Key, new MemoryStream([1, 2, 3]), 3, TestContext.Current.CancellationToken);

        Assert.Equal(MotteBlobErrorCodes.ProviderUnavailable, written.Error!.Code);
        Assert.DoesNotContain("secret", Why(written), StringComparison.OrdinalIgnoreCase);

        server.FailPuts = false;
        var limited = new MotteBlobDigestingStream(new MemoryStream(new byte[16]), maxBytes: 4);
        Assert.Throws<MotteBlobSizeExceededException>(() =>
            provider.WriteAsync("docs", Key, limited, 16, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult());
        Assert.DoesNotContain(server.Requests, static request => request.Contains("uploads=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MidStreamFailure_RemovesIncompleteMultipartUpload()
    {
        var (provider, server) = CreateProvider();
        using var limited = new MotteBlobDigestingStream(new OpaquePayloadStream([1, 2, 3, 4, 5]), maxBytes: 4);

        await Assert.ThrowsAsync<MotteBlobSizeExceededException>(async () =>
            await provider.WriteAsync("docs", Key, limited, -1, TestContext.Current.CancellationToken));

        Assert.Contains(server.Requests, static request => request.StartsWith("POST /docs/", StringComparison.Ordinal) && request.Contains("uploads=", StringComparison.Ordinal));
        Assert.Contains(server.Requests, static request => request.StartsWith("DELETE /docs/", StringComparison.Ordinal) && request.Contains("uploadId=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnknownLength_StartsFromCurrentPositionAndUploadsOnlyTheRemainder()
    {
        var (provider, server) = CreateProvider();
        var source = new MemoryStream([1, 2, 3, 4, 5]);
        source.Position = 2;

        var written = await provider.WriteAsync("docs", Key, source, -1, TestContext.Current.CancellationToken);

        Assert.True(written.IsSuccess, Why(written));
        Assert.Equal(3, written.Value.Length);
        Assert.Equal([3, 4, 5], server.Objects[$"docs/{Key}"]);
    }

    [Fact]
    public async Task MissingObject_IsNotFound_AndReadFailureIsUnavailable()
    {
        var (provider, server) = CreateProvider();
        server.Buckets.Add("docs");
        var token = TestContext.Current.CancellationToken;

        var missing = await provider.OpenAsync("docs", Key, token);
        Assert.Equal(MotteBlobErrorCodes.NotFound, missing.Error.Code);

        server.Objects[$"docs/{Key}"] = Encoding.UTF8.GetBytes("present");
        server.FailGets = true;
        var failed = await provider.OpenAsync("docs", Key, token);
        Assert.Equal(MotteBlobErrorCodes.ProviderUnavailable, failed.Error.Code);
    }

    [Fact]
    public async Task Probe_ReportsTheConfiguredBucketReadyOrUnavailable_WithoutLeakingTheEndpoint()
    {
        var bucketOptions = new MotteMinioBlobOptions
        {
            Endpoint = "127.0.0.1:9000",
            AccessKey = "access",
            SecretKey = "secret",
            Region = "us-east-1",
            BucketName = "docs",
        };
        var server = new FakeMinioServer();
        var probe = new MotteMinioBlobProbe(
            OptionsFactory.Create(bucketOptions),
            OptionsFactory.Create(new MotteBlobStoringOptions()),
            new TestMinioClientFactory(bucketOptions, server));

        server.Buckets.Add("docs");
        Assert.True((await probe.CheckAsync(TestContext.Current.CancellationToken)).IsSuccess);
        Assert.Equal("blob-minio", probe.Name);

        server.Buckets.Clear();
        var failed = await probe.CheckAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Health.MinioUnavailable", failed.Error!.Code);
        Assert.DoesNotContain("127.0.0.1", failed.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Options_RejectIncompleteOrMalformedSettings()
    {
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions().Validate());
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions { Endpoint = "ftp://host" , AccessKey = "a", SecretKey = "s" }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions { Endpoint = "host:9000/path", AccessKey = "a", SecretKey = "s" }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions { Endpoint = "http://host:9000", WithSSL = true, AccessKey = "a", SecretKey = "s" }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions { Endpoint = "host:9000", SecretKey = "s" }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions { Endpoint = "host:9000", AccessKey = "a" }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions
        {
            Endpoint = "host:9000",
            AccessKey = "a",
            SecretKey = "s",
            BucketName = "Bad_Bucket",
        }.Validate());

        new MotteMinioBlobOptions
        {
            Endpoint = "https://minio.example:9443/",
            PublicEndpoint = "https://public.example:9443",
            IntranetEndpoint = "intranet.example:9000",
            AccessKey = "a",
            SecretKey = "s",
        }.Validate();
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions
        {
            Endpoint = "host:9000",
            PublicEndpoint = "ftp://public.example",
            AccessKey = "a",
            SecretKey = "s",
        }.Validate());
        Assert.Throws<ArgumentException>(() => new MotteMinioBlobOptions
        {
            Endpoint = "host:9000",
            IntranetEndpoint = "https://intranet.example/path",
            AccessKey = "a",
            SecretKey = "s",
        }.Validate());
    }

    [Fact]
    public async Task LiveMinio_MultipartRoundTripAndPresignedRead()
    {
        var target = LiveBlobTargets.Minio();
        if (target is null)
        {
            LiveBlobTargets.SkipUnlessMinio(target);
            return;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:BlobStoring:DefaultProvider"] = "minio",
                ["Motte:BlobStoring:Containers:0:Name"] = "motte-it",
                ["Motte:BlobStoring:Minio:Endpoint"] = target.Endpoint,
                ["Motte:BlobStoring:Minio:AccessKey"] = target.AccessKey,
                ["Motte:BlobStoring:Minio:SecretKey"] = target.SecretKey,
                ["Motte:BlobStoring:Minio:BucketName"] = target.Bucket,
                ["Motte:BlobStoring:Minio:WithSSL"] = target.WithSSL.ToString(),
                ["Motte:BlobStoring:Minio:Region"] = target.Region,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<MinioHostModule>(configuration);
        await using var container = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var provider = container.GetServices<IMotteBlobProvider>().Single(static candidate => candidate.Name == "minio");
        var probe = container.GetServices<IMotteDependencyProbe>().Single(static candidate => candidate.Name == "blob-minio");
        var token = TestContext.Current.CancellationToken;
        if ((await probe.CheckAsync(token)).IsFailure)
        {
            Assert.Skip("MinIO 活靶不可用或桶不存在，跳过 provider 实测。");
            return;
        }

        var payload = new byte[6 * 1024 * 1024 + 123];
        new Random(11).NextBytes(payload);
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
                ["Motte:BlobStoring:DefaultProvider"] = "minio",
                ["Motte:BlobStoring:Containers:0:Name"] = "docs",
                ["Motte:BlobStoring:Minio:Endpoint"] = "127.0.0.1:9000",
                ["Motte:BlobStoring:Minio:AccessKey"] = "access",
                ["Motte:BlobStoring:Minio:SecretKey"] = "secret",
                ["Motte:BlobStoring:Minio:Region"] = "us-east-1",
                ["Motte:BlobStoring:Minio:BucketName"] = "docs",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<MinioHostModule>(configuration);

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var bound = provider.GetRequiredService<IOptions<MotteMinioBlobOptions>>().Value;
        Assert.Equal("docs", bound.BucketName);
        Assert.Contains(provider.GetServices<IMotteBlobProvider>(), static candidate => candidate.Name == "minio");
        Assert.Contains(provider.GetServices<IMotteDependencyProbe>(), static candidate => candidate.Name == "blob-minio");
    }

    [Fact]
    public async Task EndpointUrl_IsNormalized_AndHttpsUrlEnablesTls()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Motte:BlobStoring:DefaultProvider"] = "minio",
                ["Motte:BlobStoring:Containers:0:Name"] = "docs",
                ["Motte:BlobStoring:Minio:Endpoint"] = "https://minio.example:9443",
                ["Motte:BlobStoring:Minio:PublicEndpoint"] = "https://public.example:9443",
                ["Motte:BlobStoring:Minio:IntranetEndpoint"] = "https://intranet.example:9000",
                ["Motte:BlobStoring:Minio:AccessKey"] = "access",
                ["Motte:BlobStoring:Minio:SecretKey"] = "secret",
                ["Motte:BlobStoring:Minio:Region"] = "us-east-1",
                ["Motte:BlobStoring:Minio:BucketName"] = "docs",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<MinioHostModule>(configuration);

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var blobProvider = provider.GetServices<IMotteBlobProvider>().Single(static candidate => candidate.Name == "minio");
        var token = TestContext.Current.CancellationToken;

        var defaultSigned = await blobProvider.CreateReadAccessAsync("docs", Key, TimeSpan.FromMinutes(1), token);
        Assert.True(defaultSigned.IsSuccess, Why(defaultSigned));
        Assert.StartsWith("https://minio.example:9443/docs/", defaultSigned.Value, StringComparison.Ordinal);

        var publicSigned = await blobProvider.CreateReadAccessUrlAsync("docs", Key, TimeSpan.FromMinutes(1), MotteBlobEndpointKind.Public, token);
        Assert.True(publicSigned.IsSuccess, Why(publicSigned));
        Assert.StartsWith("https://public.example:9443/docs/", publicSigned.Value, StringComparison.Ordinal);

        var intranetSigned = await blobProvider.CreateReadAccessUrlAsync("docs", Key, TimeSpan.FromMinutes(1), MotteBlobEndpointKind.Intranet, token);
        Assert.True(intranetSigned.IsSuccess, Why(intranetSigned));
        Assert.StartsWith("https://intranet.example:9000/docs/", intranetSigned.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExplicitEndpointKind_UsesTheRequestedEndpoint_AndMissingOneIsUnsupported()
    {
        var (provider, _) = CreateProvider(options =>
        {
            options.PublicEndpoint = "public.example:9000";
            options.IntranetEndpoint = "intranet.example:9000";
        });
        var token = TestContext.Current.CancellationToken;

        foreach (var (kind, host) in new[]
        {
            (MotteBlobEndpointKind.Default, "127.0.0.1:9000"),
            (MotteBlobEndpointKind.Public, "public.example:9000"),
            (MotteBlobEndpointKind.Intranet, "intranet.example:9000"),
        })
        {
            var signed = await provider.CreateReadAccessUrlAsync("docs", Key, TimeSpan.FromMinutes(1), kind, token);
            Assert.True(signed.IsSuccess, Why(signed));
            Assert.StartsWith($"http://{host}/docs/", signed.Value, StringComparison.Ordinal);
        }

        var (missingProvider, _) = CreateProvider();
        var missing = await missingProvider.CreateReadAccessUrlAsync("docs", Key, TimeSpan.FromMinutes(1), MotteBlobEndpointKind.Public, token);
        Assert.Equal(MotteBlobErrorCodes.Unsupported, missing.Error!.Code);
    }

    static string Why<T>(MotteResult<T> result) where T : notnull
        => result.IsFailure ? result.Error.Message : string.Empty;
}

[DependsOn(typeof(MotteBlobStoringMinioModule))]
sealed class MinioHostModule : MotteModule;

sealed class FixedHttpClientFactory(HttpClient client) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => client;
}

sealed class TestMinioClientFactory(MotteMinioBlobOptions options, HttpMessageHandler handler) : IMotteMinioClientFactory
{
    readonly Dictionary<MotteBlobEndpointKind, IMinioClient> _clients = [];

    public IMinioClient Create(MotteBlobEndpointKind endpoint)
    {
        if (_clients.TryGetValue(endpoint, out var existing))
        {
            return existing;
        }

        var configured = endpoint switch
        {
            MotteBlobEndpointKind.Default => options.Endpoint,
            MotteBlobEndpointKind.Public => options.PublicEndpoint,
            MotteBlobEndpointKind.Intranet => options.IntranetEndpoint,
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException($"No test endpoint configured for {endpoint}.");
        }

        var builder = new MinioClient()
            .WithEndpoint(configured)
            .WithCredentials(options.AccessKey!, options.SecretKey!)
            .WithHttpClient(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) });
        if (options.WithSSL)
        {
            builder.WithSSL();
        }

        if (!string.IsNullOrWhiteSpace(options.Region))
        {
            builder.WithRegion(options.Region);
        }

        var client = builder.Build();
        _clients[endpoint] = client;
        return client;
    }
}

sealed class FakeMinioServer : HttpMessageHandler
{
    public Dictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Buckets { get; } = new(StringComparer.Ordinal) { "docs" };

    public List<string> Requests { get; } = [];

    public bool FailPuts { get; set; }

    public bool FailGets { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.NotNull(request.RequestUri);
        var method = request.Method.Method;
        var path = request.RequestUri!.AbsolutePath.Trim('/');
        var slash = path.IndexOf('/');
        var bucket = slash < 0 ? path : path[..slash];
        var key = slash < 0 ? string.Empty : path[(slash + 1)..];
        Requests.Add($"{method} /{path}{request.RequestUri.Query}");

        if (method == HttpMethod.Get.Method && key.Length == 0 && request.RequestUri.Query.Contains("uploads=", StringComparison.Ordinal))
        {
            var prefix = QueryValue(request.RequestUri.Query, "prefix") ?? string.Empty;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<ListMultipartUploadsResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">"
                    + "<Bucket>docs</Bucket><KeyMarker></KeyMarker><UploadIdMarker></UploadIdMarker>"
                    + "<NextKeyMarker></NextKeyMarker><NextUploadIdMarker></NextUploadIdMarker>"
                    + $"<Delimiter></Delimiter><Prefix>{prefix}</Prefix><MaxUploads>1000</MaxUploads><IsTruncated>false</IsTruncated>"
                    + $"<Upload><Key>{prefix}</Key><UploadId>upload-1</UploadId><Initiated>2026-12-25T00:00:00.000Z</Initiated></Upload>"
                    + "</ListMultipartUploadsResult>"),
            };
        }

        if (method == HttpMethod.Post.Method && key.Length > 0 && request.RequestUri.Query.Contains("uploads=", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<InitiateMultipartUploadResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">"
                    + $"<Bucket>{bucket}</Bucket><Key>{key}</Key><UploadId>upload-1</UploadId>"
                    + "</InitiateMultipartUploadResult>"),
            };
        }

        if (method == HttpMethod.Delete.Method && key.Length > 0 && request.RequestUri.Query.Contains("uploadId=", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        if (method == HttpMethod.Get.Method && key.Length > 0 && request.RequestUri.Query.Contains("X-Amz-Signature", StringComparison.OrdinalIgnoreCase))
        {
            if (FailGets)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            return Objects.TryGetValue($"{bucket}/{key}", out var data)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (method == HttpMethod.Head.Method && key.Length == 0)
        {
            return Buckets.Contains(bucket) ? new HttpResponseMessage(HttpStatusCode.OK) : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (method == HttpMethod.Head.Method)
        {
            if (!Objects.TryGetValue($"{bucket}/{key}", out var data))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            var head = new HttpResponseMessage(HttpStatusCode.OK);
            head.Content = new ByteArrayContent([]);
            head.Content.Headers.ContentLength = data.Length;
            head.Headers.ETag = new EntityTagHeaderValue("\"etag-1\"");
            return head;
        }

        if (method == HttpMethod.Put.Method && key.Length == 0)
        {
            Buckets.Add(bucket);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }

        if (method == HttpMethod.Put.Method)
        {
            if (FailPuts)
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            if (!Buckets.Contains(bucket))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            var body = request.Content is null
                ? []
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            Objects[$"{bucket}/{key}"] = body;
            var put = new HttpResponseMessage(HttpStatusCode.OK);
            put.Headers.ETag = new EntityTagHeaderValue("\"etag-1\"");
            return put;
        }

        if (method == HttpMethod.Delete.Method)
        {
            Objects.Remove($"{bucket}/{key}");
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        return new HttpResponseMessage(HttpStatusCode.BadRequest);
    }

    static string? QueryValue(string query, string name)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            if (equals > 0 && string.Equals(pair[..equals], name, StringComparison.Ordinal))
            {
                return Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
            }
        }

        return null;
    }
}

sealed class OpaquePayloadStream(byte[] data) : Stream
{
    int _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = Math.Min(count, data.Length - _position);
        data.AsSpan(_position, read).CopyTo(buffer.AsSpan(offset, read));
        _position += read;
        return read;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = Math.Min(buffer.Length, data.Length - _position);
        data.AsSpan(_position, read).CopyTo(buffer.Span);
        _position += read;
        return ValueTask.FromResult(read);
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
