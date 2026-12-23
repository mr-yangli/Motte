using Microsoft.Extensions.DependencyInjection;
using QuickSql;
using QuickSql.Schema;
using Motte.Idempotency.QuickSql;
using Motte.Data;
using Motte.Domain.Repositories;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.QuickSql;
using Motte.Security;
using Motte.Uow;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>
/// Runs the provider-sensitive parts of Motte against real servers instead of only SQLite: the SQL
/// migration runner, index creation behind the retention predicates, and the tracked repository path with
/// its tenant filter.
/// </summary>
/// <remarks>
/// <para>
/// Every fact skips unless <c>MOTTE_LIVE_DB=1</c> and the target answers, so the offline gate stays green
/// and a run says what it actually covered. Counting and cleanup go through the ORM rather than hand-written
/// SQL: an unquoted identifier in raw text is folded to lower case by PostgreSQL, which made the harness
/// report a missing table that the framework had in fact created.
/// </para>
/// </remarks>
public sealed class MotteLiveDbTests
{
    // A per-run table name, all lower case, so no server's identifier folding can make the create and the
    // drop disagree, and a previous run's leftover cannot collide with this one.
    readonly string _probeTable = "motte_live_doc_" + Guid.NewGuid().ToString("N")[..8];

    /// <summary>The providers this book knows how to reach, when the live switch is on.</summary>
    public static TheoryData<DbKind> ConfiguredTargets { get; } = new(
        DbKind.PostgreSql, DbKind.MySql, DbKind.Xugu, DbKind.OceanBase);

    /// <summary>
    /// Live facts are opt-in. The offline gate stays green on a machine with no servers, and a provider
    /// defect gets triaged on purpose instead of showing up as a red run nobody asked for.
    /// </summary>
    static void RequireLiveSwitch()
    {
        if (Environment.GetEnvironmentVariable("MOTTE_LIVE_DB") != "1")
        {
            Assert.Skip("跨 Provider 活靶默认关：设 MOTTE_LIVE_DB=1 开启（见 docs/testing.md）。");
        }
    }

    [Theory]
    [MemberData(nameof(ConfiguredTargets))]
    public async Task MigrationScripts_ApplyInOrderRecordAndRefuseToRerun(DbKind kind)
    {
        RequireLiveSwitch();
        await LiveDbTargets.SkipUnlessAvailableAsync(kind);

        // Two versions, the second one deliberately two statements: a script that changes the shape and
        // backfills it is the ordinary case, and some servers run only the first statement of a batched
        // command — which is why the runner splits (MotteSqlScript).
        var history = new ScriptHistory(
            ("0001", "create", $"CREATE TABLE {_probeTable} (Id BIGINT NOT NULL, Title VARCHAR(64) NULL)"),
            ("0002", "seed", $"INSERT INTO {_probeTable} (Id, Title) VALUES (1, 'first'); INSERT INTO {_probeTable} (Id, Title) VALUES (2, 'second')"));

        using var provider = await BuildAsync(kind, history);
        await ResetAsync(provider);

        var report = await MotteDbMigrator.RunAsync(provider, new MotteMigrationOptions { SeedData = false }, TestContext.Current.CancellationToken);
        Assert.Equal(["live:0001", "live:0002"], report.SqlMigrations);

        using (var verify = provider.CreateScope())
        {
            Assert.Equal(2, await MigrationCountAsync(verify.ServiceProvider));
            Assert.Equal(2, await ProbeCountAsync(verify.ServiceProvider, _probeTable));
        }

        // A rerun must be a no-op: this is what makes re-running the migrator safe during a rollout.
        var again = await MotteDbMigrator.RunAsync(provider, new MotteMigrationOptions { SeedData = false }, TestContext.Current.CancellationToken);
        Assert.Equal([], again.SqlMigrations);

        await DropProbeTableAsync(provider, kind);
    }

    [Theory]
    [MemberData(nameof(ConfiguredTargets))]
    public async Task EditedScriptIsRefusedOnEveryTarget(DbKind kind)
    {
        RequireLiveSwitch();
        await LiveDbTargets.SkipUnlessAvailableAsync(kind);

        var history = new ScriptHistory(("0001", "create", $"CREATE TABLE {_probeTable} (Id BIGINT NOT NULL, Title VARCHAR(64) NULL)"));
        using var provider = await BuildAsync(kind, history);
        await ResetAsync(provider);
        await MotteDbMigrator.RunAsync(provider, new MotteMigrationOptions { SeedData = false }, TestContext.Current.CancellationToken);

        // The usual accident: someone amended a released script instead of adding a new one.
        history.Replace("0001", $"CREATE TABLE {_probeTable} (Id BIGINT NOT NULL, Title VARCHAR(128) NULL)");
        var failure = await Assert.ThrowsAsync<MotteSqlMigrationException>(
            async () => await MotteDbMigrator.RunAsync(provider, new MotteMigrationOptions { SeedData = false }, TestContext.Current.CancellationToken));
        Assert.Contains("live:0001", failure.Message, StringComparison.Ordinal);

        await DropProbeTableAsync(provider, kind);
    }

    /// <summary>
    /// Pins what a script that stops halfway leaves behind on each live target — the fact §5.4 tells operators
    /// about MySQL's implicit DDL commit, measured rather than assumed.
    /// </summary>
    [Theory]
    [MemberData(nameof(ConfiguredTargets))]
    public async Task FailedScript_KeepsTheDdlThatAlreadyCommitted(DbKind kind)
    {
        RequireLiveSwitch();
        await LiveDbTargets.SkipUnlessAvailableAsync(kind);

        // Statement one is DDL, statement two fails. A server that commits DDL implicitly keeps the table and
        // still records nothing, so the retry runs the same CREATE again — the reason a MySQL script has to be
        // written repeatable.
        var history = new ScriptHistory(("0001", "half",
            $"CREATE TABLE {_probeTable} (Id BIGINT NOT NULL); INSERT INTO {_probeTable}_missing (Id) VALUES (1)"));

        using var provider = await BuildAsync(kind, history);
        await ResetAsync(provider);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () => await MotteDbMigrator.RunAsync(
            provider, new MotteMigrationOptions { SeedData = false }, TestContext.Current.CancellationToken));

        // The migrator's own message says how to resume; the script that stopped it comes from the runner one
        // level down, so what an operator needs is on the inner exception.
        Assert.Contains("live:0001", failure.InnerException!.Message, StringComparison.Ordinal);

        // No version row either way: the run is identifiable as failed, which is what makes retrying it the
        // documented recovery instead of a silently skipped script.
        using (var verify = provider.CreateScope())
        {
            Assert.Equal(0, await MigrationCountAsync(verify.ServiceProvider));
        }

        // The probe itself, on a table no script ever created: without this row a driver that answers a
        // missing object with an empty result set would report every table as surviving.
        Assert.False(await TableExistsAsync(provider, $"{_probeTable}_missing"));
        Assert.Equal(kind is DbKind.MySql or DbKind.OceanBase or DbKind.Xugu, await TableExistsAsync(provider, _probeTable));

        // The repeatable shape recovers on every target: the same version, rewritten with IF NOT EXISTS, runs
        // to completion whether or not the earlier table survived.
        history.Replace("0001",
            $"CREATE TABLE IF NOT EXISTS {_probeTable} (Id BIGINT NOT NULL); INSERT INTO {_probeTable} (Id) VALUES (1)");
        var recovered = await MotteDbMigrator.RunAsync(provider, new MotteMigrationOptions { SeedData = false }, TestContext.Current.CancellationToken);
        Assert.Equal(["live:0001"], recovered.SqlMigrations);

        using (var after = provider.CreateScope())
        {
            Assert.Equal(1, await MigrationCountAsync(after.ServiceProvider));
            Assert.Equal(1, await ProbeCountAsync(after.ServiceProvider, _probeTable));
        }

        await DropProbeTableAsync(provider, kind);
    }

    [Theory]
    [MemberData(nameof(ConfiguredTargets))]
    public async Task RetentionDeletesOnlyWhatItsPredicatesAllow(DbKind kind)
    {
        RequireLiveSwitch();
        await LiveDbTargets.SkipUnlessAvailableAsync(kind);

        using var provider = await BuildAsync(kind, new ScriptHistory());
        await ResetAsync(provider);
        var now = DateTime.UtcNow.AddMinutes(-5);

        // Both rows are past expiry, but only the completed one is garbage: the in-progress row holds a live
        // lease. Whether that distinction survives depends on real SQL, so it is checked per provider.
        await InsertAsync(provider, IdempotencyRow("live-completed", 2, now));
        await InsertAsync(provider, IdempotencyRow("live-in-progress", 1, now));

        using var scope = provider.CreateScope();
        var removed = await scope.ServiceProvider.GetRequiredService<MotteRetentionRunner>()
            .RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, removed);
        Assert.Equal(1, await IdempotencyCountAsync(scope.ServiceProvider));
    }

    [Theory]
    [MemberData(nameof(ConfiguredTargets))]
    public async Task RepositoryWritesStayOnTheTrackedPath(DbKind kind)
    {
        RequireLiveSwitch();
        await LiveDbTargets.SkipUnlessAvailableAsync(kind);

        using var provider = await BuildAsync(kind, new ScriptHistory());
        await ResetAsync(provider);

        long id;
        using (var scope = provider.CreateScope())
        using (scope.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(new TenantInfo(7, "live-tenant", "Live")))
        {
            var repository = scope.ServiceProvider.GetRequiredService<IRepository<RepoDoc, long>>();
            var doc = new RepoDoc { Id = 900_001, Title = "live-created" };
            await repository.InsertAsync(doc, autoSave: true, TestContext.Current.CancellationToken);
            id = doc.Id;

            doc.Title = "live-renamed";
            await repository.UpdateAsync(doc, autoSave: true, TestContext.Current.CancellationToken);
            Assert.Equal("live-renamed", (await repository.GetAsync(id, TestContext.Current.CancellationToken)).Title);
        }

        // Another tenant must not see it: the mandatory filter is enforced by the session the repository
        // writes through, which is why repositories exist here rather than raw statements.
        using (var other = provider.CreateScope())
        using (other.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(new TenantInfo(8, "other", "Other")))
        {
            Assert.Null(await other.ServiceProvider.GetRequiredService<IRepository<RepoDoc, long>>()
                .FindAsync(id, TestContext.Current.CancellationToken));
        }

        using (var cleanup = provider.CreateScope())
        using (cleanup.ServiceProvider.GetRequiredService<ICurrentTenant>().Change(new TenantInfo(7, "live-tenant", "Live")))
        {
            var repository = cleanup.ServiceProvider.GetRequiredService<IRepository<RepoDoc, long>>();
            await repository.DeleteAsync(id, autoSave: true, TestContext.Current.CancellationToken);
            Assert.Null(await repository.FindAsync(id, TestContext.Current.CancellationToken));
        }
    }

    static MotteIdempotencyRecord IdempotencyRow(string id, int status, DateTime expiresAt)
        => new()
        {
            Id = id,
            Fingerprint = new string('f', 64),
            LeaseId = "lease-" + id,
            Status = status,
            ExpiresAt = expiresAt,
            CreatedAt = expiresAt.AddHours(-1),
            ResponseHeaders = "{}",
        };

    static async Task<ServiceProvider> BuildAsync(DbKind kind, IMotteSqlMigrationContributor history)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddMotteApplication<LiveDbHostModule>();
        services.AddSingleton(history);
        services.AddMotteQuickSqlOrm(kind, LiveDbTargets.Connection(kind)!, builder =>
        {
            builder.SchemaSync = SchemaSyncPolicy.Execute;
            builder.ForceSchemaSync = true;
        });

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        // Structure sync is an explicit step here, because a request path must never alter a production
        // schema; a live host has to run it before its tables exist, as the SQLite hosts do.
        await MotteQuickSqlSchema.SyncStructureAsync(provider, TestContext.Current.CancellationToken);
        return provider;
    }

    static async Task ResetAsync(ServiceProvider provider)
    {
        // Rows, not tables: the framework reads its own history table, and a dropped one would read back as
        // an empty history, making a rerun look like a first run.
        using var scope = provider.CreateScope();
        var orm = scope.ServiceProvider.GetRequiredService<QuickSqlOrm>();
        await orm.Delete<MotteSqlMigrationRun>()
            .Where(row => row.Contributor == "live").ExecuteAffrowsAsync(TestContext.Current.CancellationToken);
        await orm.Delete<MotteIdempotencyRecord>()
            .Where(row => row.Id.StartsWith("live-", StringComparison.Ordinal))
            .ExecuteAffrowsAsync(TestContext.Current.CancellationToken);
        await orm.Delete<RepoDoc>()
            .Where(row => row.Title.StartsWith("live-", StringComparison.Ordinal))
            .ExecuteAffrowsAsync(TestContext.Current.CancellationToken);
    }

    async Task DropProbeTableAsync(ServiceProvider provider, DbKind kind)
    {
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Ado.ExecuteNonQueryAsync($"DROP TABLE IF EXISTS {_probeTable}");
    }

    static async Task<int> MigrationCountAsync(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<MotteSqlMigrationRun>()
            .Where(row => row.Contributor == "live")
            .CountAsync(TestContext.Current.CancellationToken);
    }

    static async Task<int> IdempotencyCountAsync(IServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Select<MotteIdempotencyRecord>().CountAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Whether the probe table is readable. A driver error is read as "absent": the same provider just ran a
    /// script, so anything other than a missing object here is the harness rather than the server.
    /// </summary>
    static async Task<bool> TableExistsAsync(ServiceProvider provider, string table)
    {
        try
        {
            using var scope = provider.CreateScope();
            await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
                .Ado.QueryAsync<int>($"SELECT COUNT(*) AS Value FROM {table}");
            return true;
        }
        catch (Exception exception) when (exception is not Xunit.Sdk.XunitException)
        {
            return false;
        }
    }

    static async Task<int> ProbeCountAsync(IServiceProvider provider, string table)
    {
        using var scope = provider.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Ado.QueryAsync<int>($"SELECT COUNT(*) AS Value FROM {table}");
        // The scalar is the value inside the single returned row; counting the rows would always answer 1.
        return rows.First();
    }

    static async Task InsertAsync(ServiceProvider provider, MotteIdempotencyRecord record)
    {
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<QuickSqlOrm>()
            .Insert(record).ExecuteAffrowsAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A script history the test controls, so versions and edited text are exact.</summary>
    sealed class ScriptHistory(params (string Version, string Name, string Sql)[] scripts) : IMotteSqlMigrationContributor
    {
        readonly List<MotteSqlMigration> migrations = [.. scripts.Select(script =>
            new MotteSqlMigration(script.Version, script.Name, script.Sql, MotteSqlMigration.ComputeChecksum(script.Sql)))];

        public string Name => "live";

        public IReadOnlyList<MotteSqlMigration> GetMigrations() => [.. migrations];

        public void Replace(string version, string sql)
        {
            var index = migrations.FindIndex(migration => migration.Version == version);
            migrations[index] = migrations[index] with { Sql = sql, Checksum = MotteSqlMigration.ComputeChecksum(sql) };
        }
    }
}

[DependsOn(
    typeof(MotteQuickSqlModule),
    typeof(MotteMultiTenancyModule),
    typeof(MotteDataModule),
    typeof(MotteSecurityModule),
    typeof(MotteIdempotencyQuickSqlModule))]
sealed class LiveDbHostModule : MotteModule;
