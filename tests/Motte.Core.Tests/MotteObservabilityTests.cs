using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuickSql;
using QuickSql.Schema;
using Motte.AspNetCore.Health;
using Motte.Diagnostics;
using Motte.Health;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.QuickSql;
using Motte.Results;
using Motte.Security;
using Motte.Uow;
using System.Diagnostics.Metrics;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Pins the framework-side observability surface: the instruments §12.3 promises, and what the health
/// endpoints are allowed to say.
/// </summary>
/// <remarks>
/// Metric assertions look for a measurement carrying the expected tag rather than an absolute total. The
/// instruments are static and xUnit runs classes in parallel, so a total would count another class's work and
/// fail for reasons unrelated to the code under test.
/// </remarks>
[Collection("Framework instruments")]
public sealed class MotteObservabilityTests : IAsyncLifetime
{
    readonly List<(WebApplication Application, string Database)> _hosts = [];

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        foreach (var (application, database) in _hosts)
        {
            await application.StopAsync(TestContext.Current.CancellationToken);
            await application.DisposeAsync();
            Delete(database);
        }
    }

    [Fact]
    public async Task AppliedScript_EmitsTheMigrationInstruments()
    {
        using var capture = new InstrumentCapture();
        var database = TempDatabase("applied");
        using var provider = BuildMigrator(database,
            new ManualHistory(("0001", "create", "CREATE TABLE MetricsProbe (Id INTEGER PRIMARY KEY);")));

        var report = await MotteDbMigrator.RunAsync(provider, null, TestContext.Current.CancellationToken);

        Assert.Equal(["orders:0001"], report.SqlMigrations);
        Assert.True(capture.Count("motte.sql_migration.applied", "outcome", "applied") > 0,
            "an applied script published no motte.sql_migration.applied measurement");
        Assert.True(capture.Count("motte.sql_migration.duration") > 0,
            "an applied script published no duration, so a stalling deploy would be invisible");
        Delete(database);
    }

    [Fact]
    public async Task WorkUnitRecordsWhetherItCommitted()
    {
        using var capture = new InstrumentCapture();
        var database = TempDatabase("uow");
        using var provider = BuildMigrator(database, new ManualHistory());

        // One unit of work per scope, so the two outcomes need two scopes.
        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            await using (var committed = await manager.BeginAsync(cancellationToken: TestContext.Current.CancellationToken))
            {
                await committed.CommitAsync(TestContext.Current.CancellationToken);
            }
        }

        using (var scope = provider.CreateScope())
        {
            var manager = scope.ServiceProvider.GetRequiredService<IMotteUnitOfWorkManager>();
            await using (var aborted = await manager.BeginAsync(cancellationToken: TestContext.Current.CancellationToken))
            {
                await aborted.RollbackAsync(TestContext.Current.CancellationToken);
            }
        }

        Assert.True(capture.Count("motte.unit_of_work.completed", "outcome", "committed") > 0,
            "a committed work unit published no measurement");
        Assert.True(capture.Count("motte.unit_of_work.completed", "outcome", "aborted") > 0,
            "a rolled back work unit published no measurement, so a write-path failure rate is unmeasurable");
        Delete(database);
    }

    [Fact]
    public async Task FailingScript_EmitsFailedOutcomeAndLeavesNothingOnSqlite()
    {
        using var capture = new InstrumentCapture();
        var database = TempDatabase("failed");
        using (var provider = BuildMigrator(database, new ManualHistory(("0001", "half",
            "CREATE TABLE MetricsHalf (Id INTEGER PRIMARY KEY); INSERT INTO MetricsMissing (Id) VALUES (1);"))))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await MotteDbMigrator.RunAsync(provider, null, TestContext.Current.CancellationToken));

            // SQLite is transactional for DDL, so a script that stopped halfway leaves nothing. That is the
            // contrast the live book measures on MySQL and Xugu, where the table does survive.
            Assert.False(await TableExistsAsync(provider, "MetricsHalf"));
        }

        Assert.True(capture.Count("motte.sql_migration.applied", "outcome", "failed") > 0,
            "a script that stopped halfway published no failed measurement");
        Delete(database);
    }

    [Fact]
    public async Task Readiness_TellsWhichProbeRefusedWithoutRepeatingWhatItSaid()
    {
        var client = await StartAsync(failingProbe: true);

        var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        Assert.Equal(StatusCodes.Status200OK, (int)live.StatusCode);
        Assert.Contains("Alive", await live.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        var body = await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, (int)ready.StatusCode);

        // The probe name is what an operator acts on. The probe's own text names a host and port, and a caller
        // that has proved nothing about itself is not the audience for that.
        Assert.Contains("broken", body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-host", body, StringComparison.Ordinal);
        Assert.DoesNotContain("6432", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Readiness_IsGreenWhenEveryProbeAnswers()
    {
        var client = await StartAsync(failingProbe: false);
        var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        var body = await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(StatusCodes.Status200OK, (int)ready.StatusCode);
        Assert.Contains("Ready", body, StringComparison.Ordinal);
        Assert.Contains("[]", body, StringComparison.Ordinal);
    }

    static string TempDatabase(string purpose)
        => Path.Combine(Path.GetTempPath(), $"motte-obs-{purpose}-{Guid.NewGuid():N}.db");

    static void Delete(string database)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(database))
        {
            File.Delete(database);
        }
    }

    async Task<HttpClient> StartAsync(bool failingProbe)
    {
        var database = TempDatabase("health");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddMotteApplication<ObservabilityHostModule>();
        builder.Services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={database}", schema =>
        {
            schema.SchemaSync = SchemaSyncPolicy.Execute;
            schema.ForceSchemaSync = true;
        });
        builder.Services.AddSingleton<IMotteDependencyProbe>(
            failingProbe
                ? new BrokenProbe()
                : new NamedProbe("healthy"));

        var application = builder.Build();
        await MotteQuickSqlSchema.SyncStructureAsync(application.Services, TestContext.Current.CancellationToken);
        application.UseRouting();
        application.MapMotteHealthEndpoints();
        await application.StartAsync(TestContext.Current.CancellationToken);
        _hosts.Add((application, database));

        var address = application.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new HttpClient { BaseAddress = new Uri(address) };
    }

    static ServiceProvider BuildMigrator(string database, IMotteSqlMigrationContributor history)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddMotteApplication<ObservabilityHostModule>();
        services.AddMotteSqlMigrations(history);
        services.AddMotteQuickSqlOrm(DbKind.Sqlite, $"Data Source={database}", schema =>
        {
            schema.SchemaSync = SchemaSyncPolicy.Execute;
            schema.ForceSchemaSync = true;
        });
        var provider = services.BuildServiceProvider();
        MotteQuickSqlSchema.SyncStructureAsync(provider, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
        return provider;
    }

    static async Task<bool> TableExistsAsync(ServiceProvider provider, string table)
    {
        using var scope = provider.CreateScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Ado.QueryAsync<int>($"SELECT COUNT(*) AS Value FROM {table}");
            return true;
        }
        catch (Exception exception) when (exception is not Xunit.Sdk.XunitException)
        {
            return false;
        }
    }

    [DependsOn(typeof(MotteQuickSqlModule), typeof(MotteMultiTenancyModule), typeof(MotteSecurityModule))]
    sealed class ObservabilityHostModule : MotteModule;

    /// <summary>Collects what the framework published while it is registered.</summary>
    sealed class InstrumentCapture : IDisposable
    {
        readonly List<(string Instrument, KeyValuePair<string, object?>[] Tags)> _measurements = [];
        readonly object _gate = new();
        readonly MeterListener _listener = new();

        public InstrumentCapture()
        {
            _listener.InstrumentPublished = static (instrument, listener) =>
            {
                if (string.Equals(instrument.Meter.Name, MotteDiagnostics.Name, StringComparison.Ordinal))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            // A closure, not a static lambda: the state parameter is what the overload without state leaves null.
            _listener.SetMeasurementEventCallback<long>(
                (instrument, _, tags, _) => Record(instrument, tags));
            _listener.SetMeasurementEventCallback<double>(
                (instrument, _, tags, _) => Record(instrument, tags));
            _listener.Start();
        }

        void Record(Instrument instrument, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            lock (_gate)
            {
                _measurements.Add((instrument.Name, tags.ToArray()));
            }
        }

        /// <summary>How many measurements reached this instrument, optionally narrowed to one tag value.</summary>
        public int Count(string instrumentName, string? tagName = null, string? tagValue = null)
        {
            lock (_gate)
            {
                return _measurements.Count(measurement =>
                    string.Equals(measurement.Instrument, instrumentName, StringComparison.Ordinal)
                    && (tagName is null || measurement.Tags.Any(tag =>
                        string.Equals(tag.Key, tagName, StringComparison.Ordinal)
                        && string.Equals((string?)tag.Value, tagValue, StringComparison.Ordinal))));
            }
        }

        public void Dispose() => _listener.Dispose();
    }

    sealed class NamedProbe(string name) : IMotteDependencyProbe
    {
        public string Name => name;

        public ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteResult.Success());
    }

    /// <summary>A probe whose failure text contains what must never reach the wire.</summary>
    sealed class BrokenProbe : IMotteDependencyProbe
    {
        public string Name => "broken";

        public ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(MotteResult.Failure(new MotteError(
                "Health.Unavailable", "connect to secret-host:6432 timed out")));
    }

    /// <summary>A script history the test controls, so versions and text are exact.</summary>
    sealed class ManualHistory(params (string Version, string Name, string Sql)[] scripts) : IMotteSqlMigrationContributor
    {
        public string Name => "orders";

        public IReadOnlyList<MotteSqlMigration> GetMigrations() => [.. scripts.Select(script =>
            new MotteSqlMigration(script.Version, script.Name, script.Sql, MotteSqlMigration.ComputeChecksum(script.Sql)))];
    }

    /// <summary>
    /// The instruments are static, so a measurement this book's listener saw may have been published by another
    /// class running at the same instant. Serialising this collection is what makes ">0" mean "this test caused
    /// it" instead of "somebody's migration ran while we were listening".
    /// </summary>
    [CollectionDefinition("Framework instruments", DisableParallelization = true)]
    public sealed class FrameworkInstrumentsCollection;
}
