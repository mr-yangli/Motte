using Microsoft.Extensions.DependencyInjection;
using QuickSql;
using QuickSql.Schema;
using Motte.BlobStoring;
using Motte.BlobStoring.QuickSql;
using Motte.Data;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.QuickSql;
using Motte.Results;
using Motte.Security;
using Motte.Uow;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the object-storage gates from docs/object-storage.md: streaming, key safety, tenant isolation,
/// authorisation, and what a provider failure may and may not leave behind.
/// </summary>
/// <remarks>
/// The local provider plus SQLite is the whole point of this book: every gate here must be provable with no
/// server. Providers that need one (MinIO, OSS) get their own live book once there are credentials, and their
/// behaviour is not claimed by these rows.
/// </remarks>
public sealed class MotteBlobStoringTests : IAsyncLifetime, IDisposable
{
    readonly string _database = Path.Combine(Path.GetTempPath(), $"motte-blob-{Guid.NewGuid():N}.db");
    readonly string _root = Path.Combine(Path.GetTempPath(), $"motte-blob-root-{Guid.NewGuid():N}");
    ServiceProvider _provider = null!;

    /// <summary>The subject the scoped <c>ICurrentUser</c> reports, set per test.</summary>
    string _subject = "u1";

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddMotteApplication<BlobHostModule>();
        services.AddScoped<ICurrentUser>(_ => new TestCurrentUser(id: _subject));
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_database}", schema =>
        {
            schema.SchemaSync = SchemaSyncPolicy.Execute;
            schema.ForceSchemaSync = true;
        });
        services.Configure<MotteBlobStoringOptions>(options =>
        {
            options.LocalRoot = _root;
            options.MaxBytes = 4L * 1024 * 1024;
            options.Containers.Add(new MotteBlobContainerOptions { Name = "docs" });
            options.Containers.Add(new MotteBlobContainerOptions { Name = "liar", Provider = "liar" });
            options.Containers.Add(new MotteBlobContainerOptions { Name = "signed", Provider = "signer" });
        });
        services.AddSingleton<IMotteBlobProvider, LyingProvider>();
        services.AddSingleton<IMotteBlobProvider, SigningProvider>();

        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await MotteQuickSqlSchema.SyncStructureAsync(_provider, TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_database))
        {
            File.Delete(_database);
        }

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    static string Why<T>(MotteResult<T> result) where T : notnull
        => result.IsFailure ? result.Error.Message : string.Empty;

    IMotteBlobStorage Storage => Scope().ServiceProvider.GetRequiredService<IMotteBlobStorage>();

    IServiceScope Scope() => _provider.CreateScope();

    static MotteBlobWriteRequest Write(string name, byte[] payload)
        => new(new MemoryStream(payload), name, "application/octet-stream", payload.Length);

    [Fact]
    public async Task WriteThenRead_RoundTripsWithTheDigestTheFrameworkComputed()
    {
        var payload = new byte[4096];
        new Random(7).NextBytes(payload);

        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
        var saved = await storage.SaveAsync("docs", Write("report.pdf", payload), TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, Why(saved));

        var opened = await storage.OpenAsync(saved.Value.Id, TestContext.Current.CancellationToken);
        Assert.True(opened.IsSuccess, Why(opened));
        await using (opened.Value)
        {
            using var reader = new BinaryReader(opened.Value.Stream);
            Assert.Equal(payload, reader.ReadBytes(payload.Length));
        }

        Assert.Equal(payload.Length, saved.Value.Length);
        Assert.Equal(64, saved.Value.Sha256.Length);
        Assert.Equal("u1", saved.Value.CreatorId);

        // The object must be gone from the bucket as well as from the table.
        Assert.True((await storage.DeleteAsync(saved.Value.Id, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task LargeStream_StaysStreamingInsteadOfBuffering()
    {
        // 8 MiB of on-demand bytes: an implementation that copies the payload into a memory stream first would
        // allocate roughly the object size here, while a streaming one pays its buffers only.
        var payload = new RepeatStream(8L * 1024 * 1024);
        var before = GC.GetAllocatedBytesForCurrentThread();

        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
        var saved = await storage.SaveAsync("docs", new MotteBlobWriteRequest(payload, "big.bin"), TestContext.Current.CancellationToken);

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // The ceiling is the container's 4 MiB, so the honest outcome is a refusal — and the point of the
        // measurement is that refusing did not require materialising the stream.
        Assert.True(saved.IsFailure);
        Assert.Equal(MotteBlobErrorCodes.TooLarge, saved.Error.Code);
        Assert.True(allocated < 1L * 1024 * 1024, $"the over-ceiling write allocated {allocated} bytes while refusing");
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("C:\\Windows\\system32\\evil")]
    [InlineData("/etc/passwd")]
    [InlineData("....")]
    [InlineData("   ")]
    public async Task HostileDisplayNames_NeverBecomeAPathOutsideTheRoot(string displayName)
    {
        var payload = new byte[] { 1, 2, 3 };
        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();

        var saved = await storage.SaveAsync("docs", Write(displayName, payload), TestContext.Current.CancellationToken);

        // Either refused outright, or stored under a key the framework built. What may not happen is a file
        // anywhere outside the configured root.
        if (saved.IsFailure)
        {
            Assert.Equal(MotteBlobErrorCodes.InvalidKey, saved.Error.Code);
        }
        else
        {
            Assert.True(MotteBlobKey.IsSafeKey(saved.Value.Key), $"key escaped the rules: {saved.Value.Key}");
            var segments = saved.Value.Key.Split('/');
            Assert.Equal("docs", segments[0]);
            Assert.Equal(5, segments.Length);
        }

        // Whatever the display name became, a caller-supplied key that tries to leave the root is refused by the
        // provider itself. That is the gate hostile input actually reaches.
        var local = scope.ServiceProvider.GetServices<IMotteBlobProvider>()
            .First(candidate => candidate.Name == MotteBlobStoringOptions.LocalProviderName);
        var escaped = await local.WriteAsync(
            "docs", "../../escape", new MemoryStream(payload), payload.Length, TestContext.Current.CancellationToken);
        Assert.True(escaped.IsFailure);
        Assert.Equal(MotteBlobErrorCodes.InvalidKey, escaped.Error.Code);
    }

    [Fact]
    public async Task AnotherTenant_CannotSeeReadDeleteOrShare()
    {
        var payload = new byte[] { 9, 8, 7 };
        string id;
        using (var writer = Scope())
        using (writer.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(new TenantInfo(11, "alpha", "Alpha")))
        {
            var saved = await writer.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                .SaveAsync("docs", Write("private.txt", payload), TestContext.Current.CancellationToken);
            Assert.True(saved.IsSuccess, Why(saved));
            id = saved.Value.Id;
        }

        using (var intruder = Scope())
        using (intruder.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(new TenantInfo(12, "beta", "Beta")))
        {
            var storage = intruder.ServiceProvider.GetRequiredService<IMotteBlobStorage>();

            // Each answer is what an absent object would say: the framework does not confirm that another
            // tenant has something.
            Assert.Equal(MotteBlobErrorCodes.NotFound, (await storage.FindAsync(id, TestContext.Current.CancellationToken)).Error.Code);
            Assert.Equal(MotteBlobErrorCodes.NotFound, (await storage.OpenAsync(id, TestContext.Current.CancellationToken)).Error.Code);
            Assert.Equal(MotteBlobErrorCodes.NotFound, (await storage.DeleteAsync(id, TestContext.Current.CancellationToken)).Error.Code);
            Assert.Equal(MotteBlobErrorCodes.NotFound, (await storage.CreateReadAccessAsync(id, TimeSpan.FromMinutes(5), TestContext.Current.CancellationToken)).Error.Code);
        }

        using (var owner = Scope())
        using (owner.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(new TenantInfo(11, "alpha", "Alpha")))
        {
            Assert.True((await owner.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                .FindAsync(id, TestContext.Current.CancellationToken)).IsSuccess);
        }
    }

    [Fact]
    public async Task ProviderOverstatingItsLength_ReportsDriftAndLeavesNothing()
    {
        var payload = new byte[64];
        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();

        var saved = await storage.SaveAsync("liar", Write("lied.bin", payload), TestContext.Current.CancellationToken);
        Assert.True(saved.IsFailure);
        Assert.Equal(MotteBlobErrorCodes.Drift, saved.Error.Code);
        Assert.Equal(0, await RowsAsync());
    }

    [Fact]
    public async Task UnknownContainerIsRefusedBeforeAnyByteMoves()
    {
        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
        var saved = await storage.SaveAsync("nope", Write("x", new byte[1]), TestContext.Current.CancellationToken);
        Assert.Equal(MotteBlobErrorCodes.UnknownContainer, saved.Error.Code);
        Assert.Equal(0, await RowsAsync());
    }

    [Fact]
    public async Task ProviderRefusingTheWrite_LeavesNoMetadataRow()
    {
        // A root that cannot hold a directory stands in for an unreachable bucket: the write fails, and nothing
        // may be recorded as though it had succeeded.
        var blocked = Path.Combine(Path.GetTempPath(), $"motte-blob-blocked-{Guid.NewGuid():N}");
        File.WriteAllText(blocked, "not a directory");
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddMotteApplication<BlobHostModule>();
        services.AddScoped<ICurrentUser>(_ => new TestCurrentUser(id: _subject));
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_database}", schema =>
        {
            schema.SchemaSync = SchemaSyncPolicy.Execute;
            schema.ForceSchemaSync = true;
        });
        services.Configure<MotteBlobStoringOptions>(options =>
        {
            options.LocalRoot = blocked;
            options.Containers.Add(new MotteBlobContainerOptions { Name = "docs" });
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();

        var saved = await storage.SaveAsync("docs", Write("nowhere.bin", new byte[16]), TestContext.Current.CancellationToken);
        Assert.True(saved.IsFailure);
        Assert.Equal(MotteBlobErrorCodes.ProviderUnavailable, saved.Error.Code);

        var rows = await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<MotteBlobRecord>().CountAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, rows);
        File.Delete(blocked);
    }

    [Fact]
    public async Task SignedAccess_RespectsTheHostCeilingAndNotTheProvidersEagerness()
    {
        var payload = new byte[16];
        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
        var saved = await storage.SaveAsync("signed", Write("share.bin", payload), TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, Why(saved));

        var tooLong = await storage.CreateReadAccessAsync(saved.Value.Id, TimeSpan.FromDays(3), TestContext.Current.CancellationToken);
        Assert.True(tooLong.IsFailure);
        Assert.Equal(MotteBlobErrorCodes.Unsupported, tooLong.Error.Code);

        var allowed = await storage.CreateReadAccessAsync(saved.Value.Id, TimeSpan.FromMinutes(10), TestContext.Current.CancellationToken);
        Assert.True(allowed.IsSuccess, Why(allowed));
        Assert.StartsWith("https://signed.invalid/", allowed.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StrangerCannotReadEvenWithTheKey()
    {
        var payload = new byte[] { 4, 5, 6 };
        using var ownerScope = Scope();
        var owner = ownerScope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
        var saved = await owner.SaveAsync("docs", Write("mine.txt", payload), TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, Why(saved));

        // A different subject in the same tenant: the row is visible to the store, so this is the grant
        // evaluator's decision rather than the tenant filter's, and the answer must still be "not found".
        _subject = "u2";
        using var strangerScope = Scope();
        var stranger = strangerScope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
        Assert.Equal(MotteBlobErrorCodes.NotFound, (await stranger.FindAsync(saved.Value.Id, TestContext.Current.CancellationToken)).Error.Code);
        Assert.Equal(MotteBlobErrorCodes.NotFound, (await stranger.OpenAsync(saved.Value.Id, TestContext.Current.CancellationToken)).Error.Code);

        // The owner still sees it, and can still remove it.
        _subject = "u1";
        using var ownerAgain = Scope();
        Assert.True((await ownerAgain.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
            .FindAsync(saved.Value.Id, TestContext.Current.CancellationToken)).IsSuccess);
    }

    async Task<int> RowsAsync()
    {
        using var scope = Scope();
        return await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<MotteBlobRecord>().CountAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A provider that reports fewer bytes than it was handed, which the framework must notice.</summary>
    sealed class LyingProvider : IMotteBlobProvider
    {
        public string Name => "liar";

        public MotteBlobCapabilities Capabilities => MotteBlobCapabilities.None;

        public ValueTask<MotteResult<MotteBlobStored>> WriteAsync(string container, string key, Stream source, long length, CancellationToken cancellationToken)
        {
            var buffer = new byte[8192];
            long read = 0;
            while (source.Read(buffer, 0, buffer.Length) > 0)
            {
                read++;
            }

            return ValueTask.FromResult(MotteResult<MotteBlobStored>.Success(new MotteBlobStored(Math.Max(0, read - 1), null)));
        }

        public ValueTask<MotteResult<Stream>> OpenAsync(string container, string key, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteBlobResults.NotFound<Stream>());

        public ValueTask<MotteResult<bool>> DeleteAsync(string container, string key, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteResult<bool>.Success(true));

        public ValueTask<MotteResult<string>> CreateReadAccessAsync(string container, string key, TimeSpan lifetime, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteBlobResults.Failure<string>(MotteBlobErrorCodes.Unsupported, "no"));
    }

    /// <summary>A provider that can sign URLs, so the host's ceiling is the only thing narrowing access.</summary>
    sealed class SigningProvider : IMotteBlobProvider
    {
        public string Name => "signer";

        public MotteBlobCapabilities Capabilities => MotteBlobCapabilities.SignedReadUrls | MotteBlobCapabilities.Stat;

        public ValueTask<MotteResult<MotteBlobStored>> WriteAsync(string container, string key, Stream source, long length, CancellationToken cancellationToken)
        {
            var buffer = new byte[8192];
            long read = 0;
            int got;
            while ((got = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                read += got;
            }

            return ValueTask.FromResult(MotteResult<MotteBlobStored>.Success(new MotteBlobStored(read, null)));
        }

        public ValueTask<MotteResult<Stream>> OpenAsync(string container, string key, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteBlobResults.NotFound<Stream>());

        public ValueTask<MotteResult<bool>> DeleteAsync(string container, string key, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteResult<bool>.Success(true));

        public ValueTask<MotteResult<string>> CreateReadAccessAsync(string container, string key, TimeSpan lifetime, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteResult<string>.Success($"https://signed.invalid/{container}/{lifetime.TotalMinutes:F0}"));
    }

    /// <summary>Produces its length in zero bytes without ever holding them.</summary>
    sealed class RepeatStream(long length) : Stream
    {
        long _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var remaining = length - _position;
            if (remaining <= 0)
            {
                return ValueTask.FromResult(0);
            }

            var take = (int)Math.Min(buffer.Length, remaining);
            buffer[..take].Span.Clear();
            _position += take;
            return ValueTask.FromResult(take);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

[DependsOn(
    typeof(MotteBlobStoringModule),
    typeof(MotteBlobStoringQuickSqlModule),
    typeof(MotteQuickSqlModule),
    typeof(MotteMultiTenancyModule),
    typeof(MotteDataModule),
    typeof(MotteSecurityModule),
    typeof(MotteUowModule))]
sealed class BlobHostModule : MotteModule;
