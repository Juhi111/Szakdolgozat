using Npgsql;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineSelectSafetyTests
{
    [Theory]
    [InlineData("SELECT o.id FROM orders o WHERE o.status IN ('paid', 'paid')")]
    [InlineData("WITH chosen AS (SELECT id FROM orders) SELECT id FROM chosen")]
    [InlineData("SELECT count(*), coalesce(sum(amount), 0) FROM orders WHERE ordered_at >= make_date($1000000, 1, 1)")]
    [InlineData("SELECT id FROM orders WHERE EXTRACT(YEAR FROM ordered_at) = $1000000")]
    [InlineData("SELECT id FROM orders WHERE ordered_at::date BETWEEN $1000000::date AND $1000001::date")]
    [InlineData("SELECT id FROM orders WHERE date(ordered_at) BETWEEN $1000000::date AND $1000001::date")]
    [InlineData("SELECT CASE WHEN $1000000 IS NULL THEN NULL ELSE pg_catalog.make_date($1000000,1,1) END")]
    public void OrdinarySelectAndSymbolicDateExpressionsAreEligible(string sql) => RoutineSelectSafetyGuard.ValidateSyntax(sql);

    [Theory]
    [InlineData("WITH removed AS (DELETE FROM orders RETURNING *) SELECT * FROM removed")]
    [InlineData("WITH changed AS (UPDATE pg_temp.orders SET amount = 0 RETURNING *) SELECT * FROM changed")]
    [InlineData("WITH added AS (INSERT INTO temp_orders VALUES (1) RETURNING *) SELECT * FROM added")]
    [InlineData("SELECT id INTO TEMP copied FROM orders")]
    [InlineData("SELECT * FROM orders FOR UPDATE")]
    [InlineData("SELECT * FROM (SELECT * FROM orders FOR SHARE) x")]
    [InlineData("SELECT 1; DELETE FROM orders")]
    public void WritesAndLocksAreRejectedEvenForTemporaryTargets(string sql) => Assert.Throws<ArgumentException>(() => RoutineSelectSafetyGuard.ValidateSyntax(sql));

    [Theory]
    [InlineData("SELECT nextval('counter')")]
    [InlineData("SELECT setval('counter', 1)")]
    [InlineData("SELECT set_config('search_path', 'public', false)")]
    [InlineData("SELECT pg_advisory_lock(123)")]
    [InlineData("SELECT pg_notify('changes', 'unexpected')")]
    [InlineData("SELECT pg_sleep(1)")]
    [InlineData("SELECT custom_function(id) FROM orders")]
    [InlineData("SELECT app.lower(name) FROM orders")]
    [InlineData("SELECT name::app.custom_type FROM orders")]
    [InlineData("SELECT * FROM XMLTABLE('/row' PASSING '<row>1</row>' COLUMNS value app.custom_type PATH '.')")]
    [InlineData("SELECT id FROM orders WHERE id OPERATOR(app.=) 1")]
    [InlineData("SELECT id FROM orders ORDER BY id USING >")]
    [InlineData("SELECT id FROM orders TABLESAMPLE SYSTEM(10)")]
    [InlineData("SELECT id FROM pg_temp.orders")]
    [InlineData("SELECT id FROM pg_temp_15.orders")]
    [InlineData("SELECT random()")]
    public void UnknownSideEffectsAndRuntimeStateAreRejected(string sql) => Assert.Throws<InvalidOperationException>(() => RoutineSelectSafetyGuard.ValidateSyntax(sql));

    [Theory]
    [InlineData("SELECT nextval('s')", "SELECT 1")]
    [InlineData("SELECT 1", "SELECT nextval('s')")]
    public async Task StrictRunnerRejectsUnknownCallsBeforeOpeningConnection(string original, string suggested)
    {
        var options = new DatabaseConnectionOptions { Host = "invalid.invalid" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PostgreSqlRewriteExecutionService(strictRoutineReads: true)
            .RunMeasuredAsync(options, "", original, suggested, RewriteMeasurementPolicy.DefaultPairs));
    }

    [PostgreSqlMetadataFact]
    public async Task PlainSelectMeasuresOnExistingDatabaseWithoutCreatingRoutineOrDatabase()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"CREATE TABLE {f.Schema}.orders(id integer, status text); INSERT INTO {f.Schema}.orders VALUES (1, 'paid'), (2, 'new')");
        var report = await f.Run("SELECT id FROM orders WHERE status IN ('paid', 'paid')", "SELECT id FROM orders WHERE status = 'paid'");
        Assert.Equal(ResultCheckStatus.MatchingRows, report.ResultCheck.Status);
        Assert.Equal(3, report.Benchmark.Samples.Count);
        Assert.Single(new PostgreSqlPlanService().ParsePlans(report.OriginalPlanJson));
    }

    [PostgreSqlMetadataFact]
    public async Task UnverifiedResultsStopBeforeWarmupAndRepeatedMeasurement()
    {
        await using var f = await Fixture.Create();
        foreach (var (original, suggested, status) in new[]
        {
            ("SELECT 1", "SELECT 2", ResultCheckStatus.Different),
            ("SELECT '{}'::json", "SELECT '{}'::json", ResultCheckStatus.Inconclusive)
        })
        {
            var progress = new CollectedProgress();
            var error = await Assert.ThrowsAsync<RewriteExecutionException>(() => f.Run(original, suggested, progress: progress));
            Assert.Equal(status, error.ResultCheck!.Status);
            Assert.Contains("futásidőmérését kihagytuk", error.Message);
            Assert.Equal(new[] { "Eredményazonosság ellenőrzése…" }, progress.Messages);
        }
    }

    private sealed class CollectedProgress : IProgress<string>
    {
        public List<string> Messages { get; } = [];
        public void Report(string value) => Messages.Add(value);
    }

    [PostgreSqlMetadataFact]
    public async Task ViewAndFunctionOverloadCannotAdvanceSequenceDuringValidation()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"""
            CREATE SEQUENCE {f.Schema}.counter;
            CREATE VIEW {f.Schema}.dangerous AS SELECT nextval('{f.Schema}.counter') AS id;
            CREATE FUNCTION {f.Schema}.abs(text) RETURNS bigint LANGUAGE sql VOLATILE AS 'SELECT nextval(''{f.Schema}.counter'')';
            """);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run("SELECT id FROM dangerous", "SELECT id FROM dangerous"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run("SELECT abs('x'::text)", "SELECT abs('x'::text)"));
        Assert.False(await f.SequenceCalled());
    }

    [PostgreSqlMetadataFact]
    public async Task RlsAndCustomIndexExpressionAreRejectedBeforeUserExpressionsRun()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"""
            CREATE SEQUENCE {f.Schema}.counter;
            CREATE TABLE {f.Schema}.protected_rows(id integer);
            ALTER TABLE {f.Schema}.protected_rows ENABLE ROW LEVEL SECURITY;
            CREATE POLICY side_effect ON {f.Schema}.protected_rows USING (nextval('{f.Schema}.counter') > 0);
            CREATE TABLE {f.Schema}.indexed_rows(id integer);
            CREATE FUNCTION {f.Schema}.custom_index(integer) RETURNS bigint LANGUAGE sql IMMUTABLE AS 'SELECT nextval(''{f.Schema}.counter'')';
            CREATE INDEX ON {f.Schema}.indexed_rows ({f.Schema}.custom_index(id));
            """);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run("SELECT id FROM protected_rows", "SELECT id FROM protected_rows"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run("SELECT id FROM indexed_rows", "SELECT id FROM indexed_rows"));
        Assert.False(await f.SequenceCalled());
    }

    [PostgreSqlMetadataFact]
    public async Task MissingRuntimeTableAndCustomColumnTypeAreNotMeasured()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"CREATE TYPE {f.Schema}.custom_status AS ENUM ('paid'); CREATE TABLE {f.Schema}.typed_rows(id integer, state {f.Schema}.custom_status)");
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run("SELECT id FROM temporary_results", "SELECT id FROM temporary_results"));
        Assert.Contains("nem érhető el", missing.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run("SELECT id FROM typed_rows", "SELECT id FROM typed_rows"));
    }

    [PostgreSqlMetadataFact]
    public async Task NamedParameterConflictIsRejectedAtMeasurementAndRecheckedBeforeSave()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"CREATE TABLE {f.Schema}.orders(id integer); INSERT INTO {f.Schema}.orders VALUES (1)");
        const string sql = "SELECT id FROM orders WHERE id >= 1::integer";
        var measured = await f.Run(sql, sql, ["p_floor"]);
        Assert.Equal(ResultCheckStatus.MatchingRows, measured.ResultCheck.Status);
        await f.CheckNames(sql, ["p_floor"]);
        // A mérés után felvett oszlop kétértelművé teszi az eredeti, minősítés nélküli nevet.
        await f.Execute($"ALTER TABLE {f.Schema}.orders ADD COLUMN p_floor integer");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run(sql, sql, ["p_floor"]));
        Assert.Contains("p_floor", error.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.CheckNames(sql, ["p_floor"]));
    }

    [PostgreSqlMetadataFact]
    public async Task CteShadowingAViewDoesNotInspectTheUnreferencedView()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"CREATE TABLE {f.Schema}.orders(id integer); INSERT INTO {f.Schema}.orders VALUES (1); CREATE VIEW {f.Schema}.chosen AS SELECT id FROM {f.Schema}.orders");
        const string sql = "WITH chosen AS (SELECT id FROM orders) SELECT id FROM chosen";
        var result = await f.Run(sql, sql);
        Assert.Equal(ResultCheckStatus.MatchingRows, result.ResultCheck.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run("SELECT id FROM chosen", "SELECT id FROM chosen"));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly NpgsqlConnection _setup;
        private readonly DatabaseConnectionOptions _options;
        private readonly string _password;
        public string Schema { get; } = "spv_select_guard_" + Guid.NewGuid().ToString("N");
        private Fixture(NpgsqlConnection connection, NpgsqlConnectionStringBuilder builder)
        {
            _setup = connection; _password = builder.Password ?? "";
            _options = new() { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = Schema, TlsMode = DatabaseTlsMode.Disable };
        }
        public static async Task<Fixture> Create()
        {
            var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
            var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            var result = new Fixture(connection, builder);
            await result.Execute($"CREATE SCHEMA {result.Schema}");
            return result;
        }
        public Task Execute(string sql) => _setup.ExecuteTestSqlAsync(sql);
        public Task<RewriteExecutionReport> Run(string original, string suggested, IReadOnlyCollection<string>? names = null, IProgress<string>? progress = null) => new PostgreSqlRewriteExecutionService(strictRoutineReads: true, routineInputNames: names)
            .RunMeasuredAsync(_options, _password, original, suggested, 3, progress);
        public Task CheckNames(string sql, IReadOnlyCollection<string> names) => RoutineSelectSafetyGuard.ValidateParameterNamesAsync(_options, _password, sql, sql, names);
        public async Task<bool> SequenceCalled()
        {
            await using var command = new NpgsqlCommand($"SELECT is_called FROM {Schema}.counter", _setup);
            return (bool)(await command.ExecuteScalarAsync())!;
        }
        public async ValueTask DisposeAsync()
        {
            await Execute($"DROP SCHEMA {Schema} CASCADE");
            await _setup.DisposeAsync();
        }
    }
}
