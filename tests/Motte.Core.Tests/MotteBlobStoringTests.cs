using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuickSql;
using QuickSql.Schema;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Motte.AspNetCore.Health;
using Motte.BlobStoring;
using Motte.BlobStoring.QuickSql;
using Motte.Data;
using Motte.Health;
using Microsoft.AspNetCore.Builder;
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
    public async Task LargeStream_RefusesWithoutMaterialisingThePayload()
    {
        // 8 MiB of on-demand bytes against a 4 MiB container. What has to be proven is that the refusal happened
        // while streaming: the source must not have been drained (which a buffering implementation would do),
        // no file may appear, and no row may be written.
        //
        // GC.GetAllocatedBytesForCurrentThread is deliberately NOT the measurement here. An await continuation
        // can resume on another pool thread, whose counter is unrelated to the one sampled before the call, so
        // that reading drifts by megabytes of other people's work — it reported 11 MB on a path that touches
        // 81920-byte buffers. Position consumed is thread-independent and says the same thing precisely.
        var ceiling = 4L * 1024 * 1024;
        var payload = new RepeatStream(8L * 1024 * 1024);

        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
        var saved = await storage.SaveAsync("docs", new MotteBlobWriteRequest(payload, "big.bin"), TestContext.Current.CancellationToken);

        Assert.True(saved.IsFailure);
        Assert.Equal(MotteBlobErrorCodes.TooLarge, saved.Error.Code);
        Assert.True(
            payload.Position <= ceiling + 81920,
            $"the refusal read {payload.Position} bytes of an 8 MiB stream against a {ceiling} byte ceiling");
        Assert.Equal(0, await RowsAsync());
        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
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
    public async Task LocalRootWithTrailingSeparator_StillStoresAndReads()
    {
        // A configured root nearly always ends with a separator, and the containment check compares against
        // root + separator. Without trimming, every operation reports a path escape on a correct configuration.
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddMotteApplication<BlobHostModule>();
        services.AddScoped<ICurrentUser>(_ => new TestCurrentUser(id: "u1"));
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_database}", schema =>
        {
            schema.SchemaSync = SchemaSyncPolicy.Execute;
            schema.ForceSchemaSync = true;
        });
        services.Configure<MotteBlobStoringOptions>(options =>
        {
            options.LocalRoot = _root + Path.DirectorySeparatorChar;
            options.Containers.Add(new MotteBlobContainerOptions { Name = "docs" });
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();

        var saved = await storage.SaveAsync("docs", Write("tail.txt", new byte[] { 1, 2, 3 }), TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, Why(saved));
        var opened = await storage.OpenAsync(saved.Value.Id, TestContext.Current.CancellationToken);
        Assert.True(opened.IsSuccess, Why(opened));
        await using (opened.Value)
        {
            Assert.Equal(3, opened.Value.Metadata.Length);
        }
    }

    [Fact]
    public async Task StoreBeingUnreachable_IsNotReportedAsMissing()
    {
        // Folded "not found" is required for absent and forbidden objects. A store that could not be reached is
        // a different fact, and a caller that is told "missing" may act on it by dropping its own references.
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();

        // Registered before the module runs, so the module's TryAdd leaves this store in place.
        services.AddSingleton<IMotteBlobMetadataStore>(new UnreachableStore());
        services.AddMotteApplication<BlobHostModule>();
        services.AddScoped<ICurrentUser>(_ => new TestCurrentUser(id: "u1"));
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={_database}", schema =>
        {
            schema.SchemaSync = SchemaSyncPolicy.Execute;
            schema.ForceSchemaSync = true;
        });
        services.Configure<MotteBlobStoringOptions>(options =>
        {
            options.LocalRoot = _root;
            options.Containers.Add(new MotteBlobContainerOptions { Name = "docs" });
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();

        var found = await storage.FindAsync("anything", TestContext.Current.CancellationToken);
        Assert.True(found.IsFailure);
        Assert.Equal(MotteBlobErrorCodes.ProviderUnavailable, found.Error.Code);
    }

    [Fact]
    public async Task Capabilities_AnswerForTheContainerAskedAbout()
    {
        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();

        Assert.False(storage.CapabilitiesFor("docs").HasFlag(MotteBlobCapabilities.SignedReadUrls));
        Assert.True(storage.CapabilitiesFor("signed").HasFlag(MotteBlobCapabilities.SignedReadUrls));
    }

    [Fact]
    public async Task RollbackAfterWrite_RemovesTheBytesTheRowWasSupposedToDescribe()
    {
        // The bytes reach the provider before the metadata row, and the row joins the ambient unit of work. If
        // that unit of work does not commit, the object must not survive as a blob nobody can name.
        var payload = new byte[] { 11, 22, 33 };
        using (var scope = Scope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<Motte.Uow.IMotteUnitOfWorkManager>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: TestContext.Current.CancellationToken))
            {
                var saved = await scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                    .SaveAsync("docs", Write("doomed.bin", payload), TestContext.Current.CancellationToken);
                Assert.True(saved.IsSuccess, Why(saved));

                // The object is reachable while the transaction is still open: the write really happened.
                Assert.NotEmpty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
                await unitOfWork.RollbackAsync(TestContext.Current.CancellationToken);
            }
        }

        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
        Assert.Equal(0, await RowsAsync());
    }

    [Fact]
    public async Task CommitKeepsTheObjectAndTheRowTogether()
    {
        // The other half of the compensation: a committed unit of work must not have its object cleaned up.
        var payload = new byte[] { 44, 55, 66 };
        string id;
        using (var scope = Scope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<Motte.Uow.IMotteUnitOfWorkManager>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: TestContext.Current.CancellationToken))
            {
                var saved = await scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                    .SaveAsync("docs", Write("kept.bin", payload), TestContext.Current.CancellationToken);
                Assert.True(saved.IsSuccess, Why(saved));
                id = saved.Value.Id;
                await unitOfWork.CommitAsync(TestContext.Current.CancellationToken);
            }

            var found = await scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                .FindAsync(id, TestContext.Current.CancellationToken);
            Assert.True(found.IsSuccess, Why(found));
        }

        Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AbandonedUnitOfWorkAlsoCompensates()
    {
        // No Commit means rollback, including the path where a unit of work is simply dropped.
        var payload = new byte[] { 77, 88 };
        using (var scope = Scope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<Motte.Uow.IMotteUnitOfWorkManager>();
            var unitOfWork = await manager.BeginAsync(cancellationToken: TestContext.Current.CancellationToken);
            var saved = await scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                .SaveAsync("docs", Write("abandoned.bin", payload), TestContext.Current.CancellationToken);
            Assert.True(saved.IsSuccess, Why(saved));
            await unitOfWork.DisposeAsync();
        }

        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
        Assert.Equal(0, await RowsAsync());
    }

    [Fact]
    public async Task NonTransactionalWrite_IsNotCompensatedWhenItsBoundaryIsAbandoned()
    {
        // Without a transaction the row is committed by the insert itself. The boundary still calls every
        // participant's rollback on the way out, so compensating there deleted the bytes of a row that stayed.
        var token = TestContext.Current.CancellationToken;
        using (var scope = Scope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<Motte.Uow.IMotteUnitOfWorkManager>();
            var unitOfWork = await manager.BeginAsync(
                new Motte.Uow.MotteUnitOfWorkOptions { IsTransactional = false },
                token);
            var saved = await scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                .SaveAsync("docs", Write("kept.bin", new byte[] { 1, 2, 3 }), token);
            Assert.True(saved.IsSuccess, Why(saved));
            await unitOfWork.DisposeAsync();
        }

        Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
        Assert.Equal(1, await RowsAsync());
    }

    [Fact]
    public async Task TransactionalDelete_WaitsForCommitAndLeavesBothUntouchedOnRollback()
    {
        var token = TestContext.Current.CancellationToken;
        string id;
        using (var scope = Scope())
        {
            var saved = await scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                .SaveAsync("docs", Write("removable.bin", new byte[] { 9, 8, 7 }), token);
            Assert.True(saved.IsSuccess, Why(saved));
            id = saved.Value.Id;
        }

        using (var scope = Scope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<Motte.Uow.IMotteUnitOfWorkManager>();
            var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
            {
                var deleted = await storage.DeleteAsync(id, token);
                Assert.True(deleted.IsSuccess, Why(deleted));

                // The bytes outlive the row inside the transaction: a rollback brings the row back, and
                // removing the bytes before the commit would leave it describing an object that is not there.
                Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
                await unitOfWork.RollbackAsync(token);
            }

            Assert.True((await storage.FindAsync(id, token)).IsSuccess);
        }

        Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));

        using (var scope = Scope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<Motte.Uow.IMotteUnitOfWorkManager>();
            var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
            await using (var unitOfWork = await manager.BeginAsync(cancellationToken: token))
            {
                var deleted = await storage.DeleteAsync(id, token);
                Assert.True(deleted.IsSuccess, Why(deleted));
                Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
                await unitOfWork.CommitAsync(token);
            }

            Assert.True((await storage.FindAsync(id, token)).IsFailure);
        }

        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
        Assert.Equal(0, await RowsAsync());
    }

    [Fact]
    public async Task RetentionIsOffUnlessAnOperatorSetsIt()
    {
        // The object is the user's data, so the sweep must be a decision rather than a default.
        var payload = new byte[] { 1, 2 };
        using var scope = Scope();
        var saved = await scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
            .SaveAsync("docs", Write("old.bin", payload), TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, Why(saved));
        await AgeAsync(scope.ServiceProvider, saved.Value.Id, TimeSpan.FromDays(400));

        var removed = await scope.ServiceProvider.GetRequiredService<MotteRetentionRunner>()
            .RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, removed);
        Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
        Assert.Equal(1, await RowsAsync());
    }

    [Fact]
    public async Task RetentionRemovesTheRowAndAsksTheProviderForTheBytes()
    {
        var database = TempDatabase("retention");
        var root = Path.Combine(Path.GetTempPath(), $"motte-blob-retention-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddMotteApplication<BlobHostModule>();
        services.AddScoped<ICurrentUser>(_ => new TestCurrentUser(id: "u1"));
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={database}", schema =>
        {
            schema.SchemaSync = SchemaSyncPolicy.Execute;
            schema.ForceSchemaSync = true;
        });
        services.Configure<MotteBlobStoringOptions>(options =>
        {
            options.LocalRoot = root;
            options.Containers.Add(new MotteBlobContainerOptions { Name = "docs" });
        });
        services.Configure<MotteRetentionOptions>(options => options.BlobRetention = TimeSpan.FromDays(30));

        await using var provider = services.BuildServiceProvider();
        await MotteQuickSqlSchema.SyncStructureAsync(provider, TestContext.Current.CancellationToken);

        string id;
        using (var scope = provider.CreateScope())
        {
            var saved = await scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>()
                .SaveAsync("docs", Write("expired.bin", new byte[] { 5, 6 }), TestContext.Current.CancellationToken);
            Assert.True(saved.IsSuccess, Why(saved));
            id = saved.Value.Id;
            await AgeAsync(scope.ServiceProvider, id, TimeSpan.FromDays(45));
        }

        using (var sweep = provider.CreateScope())
        {
            var removed = await sweep.ServiceProvider.GetRequiredService<MotteRetentionRunner>()
                .RunAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, removed);
        }

        Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        using (var verify = provider.CreateScope())
        {
            Assert.Equal(0, await verify.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Select<MotteBlobRecord>().CountAsync(TestContext.Current.CancellationToken));
        }

        Delete(database);
        Directory.Delete(root, recursive: true);
    }

    /// <summary>Moves a row's creation time into the past, which is how an object ages without waiting.</summary>
    static async Task AgeAsync(IServiceProvider services, string id, TimeSpan age)
    {
        var orm = services.GetRequiredService<QuickSqlOrm>();
        await orm.Update<MotteBlobRecord>()
            .Set(record => record.CreationTime, DateTime.UtcNow - age)
            .Where(record => record.Id == id)
            .ExecuteAffrowsAsync(TestContext.Current.CancellationToken);
    }

    string TempDatabase(string purpose)
        => Path.Combine(Path.GetTempPath(), $"motte-blob-{purpose}-{Guid.NewGuid():N}.db");

    static void Delete(string database)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(database))
        {
            File.Delete(database);
        }
    }

    [Fact]
    public void ImpossibleBufferSizes_StopTheHostInsteadOfTheRequest()
    {
        // Configured through the module, because that is the path a deployment takes: the rules live in the
        // module's own validation, and the test must not have to reach into internals to prove they run.
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Motte:BlobStoring:BufferSize"] = "10" }).Build();

        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddMotteApplication<BlobRulesOnlyModule>(configuration);

        using var provider = services.BuildServiceProvider();
        var failure = Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(
            () => provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<MotteBlobStoringOptions>>().Value);

        Assert.Contains("BufferSize", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProbeThatCannotBeConstructed_LeavesReadinessRedAndTheEndpointAlive()
    {
        // A host that references a provider package without configuring it has an unready dependency. That must
        // answer 503, not an exception escaping the endpoint while the probe list is being built.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<IMotteDependencyProbe>(static _ => new BrokenCtorProbe());
        var app = builder.Build();
        app.UseRouting();
        app.MapMotteHealthEndpoints();
        await app.StartAsync(TestContext.Current.CancellationToken);

        try
        {
            var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, (int)ready.StatusCode);
        }
        finally
        {
            await app.StopAsync(TestContext.Current.CancellationToken);
            await app.DisposeAsync();
        }
    }

    /// <summary>A probe whose dependency is missing, which is what blows up during resolution rather than during a check.</summary>
    sealed class BrokenCtorProbe : IMotteDependencyProbe
    {
        public BrokenCtorProbe() => throw new InvalidOperationException("the provider was never configured");

        public string Name => "broken-ctor";

        public ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken) => ValueTask.FromResult(MotteResult.Success());
    }

    /// <summary>A metadata store that cannot be reached.</summary>
    sealed class UnreachableStore : IMotteBlobMetadataStore
    {
        public ValueTask<MotteResult<MotteBlobMetadata>> AddAsync(MotteBlobMetadata metadata, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteBlobResults.Unavailable<MotteBlobMetadata>("down"));

        public ValueTask<MotteResult<MotteBlobMetadata>> FindAsync(string id, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteBlobResults.Unavailable<MotteBlobMetadata>("down"));

        public ValueTask<MotteResult<bool>> RemoveAsync(string id, CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteBlobResults.Unavailable<bool>("down"));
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
    public async Task SignedAccess_WithExplicitAddress_IsPassedToTheProvider()
    {
        var payload = new byte[16];
        using var scope = Scope();
        var storage = scope.ServiceProvider.GetRequiredService<IMotteBlobStorage>();
        var saved = await storage.SaveAsync("signed", Write("share.bin", payload), TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, Why(saved));

        var explicitUrl = await storage.CreateReadAccessUrlAsync(
            saved.Value.Id, TimeSpan.FromMinutes(10), MotteBlobEndpointKind.Public, TestContext.Current.CancellationToken);
        Assert.True(explicitUrl.IsSuccess, Why(explicitUrl));
        Assert.StartsWith("https://public.signed.invalid/", explicitUrl.Value, StringComparison.Ordinal);

        IMotteBlobProvider legacy = new LyingProvider();
        var unsupported = await legacy.CreateReadAccessUrlAsync(
            "signed", "signed/2026/key", TimeSpan.FromMinutes(1), MotteBlobEndpointKind.Intranet, TestContext.Current.CancellationToken);
        Assert.Equal(MotteBlobErrorCodes.Unsupported, unsupported.Error!.Code);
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

    [Fact]
    public void KnownLength_IsReportedForSeekableSources_AndUnknownForOpaqueOnes()
    {
        var source = new MemoryStream([1, 2, 3, 4]);
        source.Position = 1;
        using (var digesting = new MotteBlobDigestingStream(source, 10))
        {
            Assert.Equal(3, digesting.TryGetRemainingLength());
        }

        using (var digesting = new MotteBlobDigestingStream(new OpaqueReadStream(), 10))
        {
            Assert.Null(digesting.TryGetRemainingLength());
        }
    }

    [Fact]
    public void ProviderAssemblies_ReferencedWithoutTheirModules_AreNotScannedIntoTheApplication()
    {
        var services = new ServiceCollection();
        services.AddMotteApplication<BlobRulesOnlyModule>();

        var blobImplementations = services
            .Where(static descriptor => descriptor.ServiceType == typeof(IMotteBlobProvider))
            .Select(static descriptor => descriptor.ImplementationType)
            .ToArray();
        Assert.Contains(typeof(LocalMotteBlobProvider), blobImplementations);
        Assert.DoesNotContain(typeof(Motte.BlobStoring.Minio.MotteMinioBlobProvider), blobImplementations);
        Assert.DoesNotContain(typeof(Motte.BlobStoring.Aliyun.MotteAliyunBlobProvider), blobImplementations);

        Assert.DoesNotContain(services, static descriptor =>
            descriptor.ServiceType == typeof(IMotteDependencyProbe)
            && descriptor.ImplementationType == typeof(Motte.BlobStoring.Minio.MotteMinioBlobProbe));
        Assert.DoesNotContain(services, static descriptor =>
            descriptor.ServiceType == typeof(IMotteDependencyProbe)
            && descriptor.ImplementationType == typeof(Motte.BlobStoring.Aliyun.MotteAliyunBlobProbe));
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

        public MotteBlobCapabilities Capabilities => MotteBlobCapabilities.SignedReadUrls;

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

        public ValueTask<MotteResult<string>> CreateReadAccessUrlAsync(
            string container, string key, TimeSpan lifetime, MotteBlobEndpointKind endpoint, CancellationToken cancellationToken)
            => endpoint == MotteBlobEndpointKind.Default
                ? CreateReadAccessAsync(container, key, lifetime, cancellationToken)
                : ValueTask.FromResult(MotteResult<string>.Success(
                    $"https://{endpoint.ToString().ToLowerInvariant()}.signed.invalid/{container}/{lifetime.TotalMinutes:F0}"));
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

    /// <summary>An HTTP-request-like stream that cannot report a length or position.</summary>
    sealed class OpaqueReadStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => 0;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(0);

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

/// <summary>The rules under test, without a database behind them.</summary>
[DependsOn(typeof(MotteBlobStoringModule))]
sealed class BlobRulesOnlyModule : MotteModule;
