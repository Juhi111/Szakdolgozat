using System.Diagnostics;
using Npgsql;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RewriteExecutionTests
{
    [Fact]
    public void Benchmark_UsesMedianInsteadOfOutlierAndKeepsImmutableSamples()
    {
        var samples = new List<BenchmarkSample> { new(1, true, 10, 5), new(2, false, 1000, 6), new(3, true, 12, 7) };
        var benchmark = new QueryBenchmark(samples);
        samples.Clear();
        Assert.Equal(12, benchmark.OriginalMedian);
        Assert.Equal(6, benchmark.SuggestedMedian);
        Assert.Equal(3, benchmark.Samples.Count);
        Assert.Contains("medián", benchmark.Summary);
    }

    [Fact]
    public void Benchmark_RejectsPartialAndInvalidMeasurements()
    {
        Assert.Throws<ArgumentException>(() => new QueryBenchmark([new(1, true, 1, 1)]));
        Assert.Throws<ArgumentException>(() => new QueryBenchmark([new(1, true, 1, 1), new(2, false, double.NaN, 1), new(3, true, 1, 1)]));
        var benchmark = new QueryBenchmark([new(1, true, 0, 0), new(2, false, 0, 0), new(3, true, 0, 0)]);
        Assert.DoesNotContain("NaN", benchmark.Summary);
        Assert.DoesNotContain("Infinity", benchmark.Summary);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidOrMultipleStatements_AreRejectedBeforeConnecting(bool strictRoutineReads)
    {
        var service = new PostgreSqlRewriteExecutionService(strictRoutineReads);
        var options = new DatabaseConnectionOptions { Host = "invalid.invalid" };
        await Assert.ThrowsAsync<ArgumentException>(() => service.RunMeasuredAsync(options, "", "DELETE FROM t", "SELECT 1", RewriteMeasurementPolicy.DefaultPairs));
        await Assert.ThrowsAsync<ArgumentException>(() => service.RunMeasuredAsync(options, "", "SELECT 1; SELECT 2", "SELECT 1", RewriteMeasurementPolicy.DefaultPairs));
        await Assert.ThrowsAsync<ArgumentException>(() => service.RunMeasuredAsync(options, "", "SELECT 1", "SELECT 1 INTO t", RewriteMeasurementPolicy.DefaultPairs));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(int.MaxValue)]
    public async Task UnsupportedPairCount_IsRejectedBeforePreparingSql(int pairs)
    {
        var service = new PostgreSqlRewriteExecutionService();

        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.RunMeasuredAsync(new(), "", "DELETE FROM t", "SELECT 1", pairs));

        Assert.Equal("measurementPairs", error.ParamName);
    }

    private sealed class CapturedProgress(Action<string>? onReport = null) : IProgress<string>
    {
        public List<string> Messages { get; } = new();
        public void Report(string message) { Messages.Add(message); onReport?.Invoke(message); }
    }
    [PostgreSqlMetadataFact]
    public async Task ExplicitPairCountKeepsVerificationWarmupAndAlternatingOrder()
    {
        var (options, password) = Connection();
        var progress = new CapturedProgress();
        var report = await new PostgreSqlRewriteExecutionService().RunMeasuredAsync(options, password, "SELECT 1 AS x", "SELECT 1 AS x", 3, progress);
        Assert.Equal(ResultCheckStatus.MatchingRows, report.ResultCheck.Status);
        Assert.Equal(new[] { true, false, true }, report.Benchmark.Samples.Select(s => s.OriginalFirst));
        Assert.Equal(3, report.Benchmark.Samples.Count);
        Assert.Equal(9, progress.Messages.Count); // Ellenőrzés, két bemelegítő és hat mért végrehajtás.
        Assert.Contains("3/3", progress.Messages[^1]);
    }

    [PostgreSqlMetadataFact]
    public async Task LiveVerification_DetectsValuesDuplicatesNullsAndUnsupportedTypes()
    {
        var (options, password) = Connection();
        var service = new PostgreSqlRewriteExecutionService();
        async Task Check(string a, string b, ResultCheckStatus status, long? count = null)
        {
            var report = await service.RunMeasuredAsync(options, password, a, b, RewriteMeasurementPolicy.DefaultPairs);
            Assert.Equal(status, report.ResultCheck.Status);
            if (count is not null)
                Assert.Equal(count, report.ResultCheck.OriginalRows);
            Assert.Equal(5, report.Benchmark.Samples.Count);
            Assert.Equal(new[] { true, false, true, false, true }, report.Benchmark.Samples.Select(s => s.OriginalFirst));
            Assert.Single(new PostgreSqlPlanService().ParsePlans(report.OriginalPlanJson));
            Assert.Single(new PostgreSqlPlanService().ParsePlans(report.SuggestedPlanJson));
        }
        await Check("SELECT x FROM (VALUES (1),(1),(NULL::int)) t(x); -- záró megjegyzés", "SELECT x FROM (VALUES (NULL::int),(1),(1)) t(x)", ResultCheckStatus.MatchingRows, 3);
        await Check("SELECT x FROM (VALUES (1),(1),(2)) t(x)", "SELECT x FROM (VALUES (1),(2),(2)) t(x)", ResultCheckStatus.Different, 3);
        await Check("SELECT 1 AS x", "SELECT 2 AS x", ResultCheckStatus.Different, 1);
        await Check("SELECT NULL::int AS x", "SELECT 1 AS x", ResultCheckStatus.Different, 1);
        await Check("SELECT 1 AS x WHERE false", "SELECT 2 AS x WHERE false", ResultCheckStatus.MatchingRows, 0);
        await Check("SELECT 1::int AS x", "SELECT 1::bigint AS x", ResultCheckStatus.Different);
        await Check("SELECT '{}'::json AS x", "SELECT '{}'::json AS x", ResultCheckStatus.Inconclusive);
        // Ismétlődő oszlopneveknél sem szabad JSON-objektummá alakítva elveszteni az első oszlopot.
        await Check("SELECT 1 AS x, 2 AS x", "SELECT 3 AS x, 2 AS x", ResultCheckStatus.Different, 1);
        await Check("WITH t AS (SELECT 1 AS x) SELECT x FROM t", "SELECT 1 AS x", ResultCheckStatus.MatchingRows, 1);
    }

    [PostgreSqlMetadataFact]
    public async Task LiveExecution_UsesReadOnlyRepeatableReadAndSupportsCancellation()
    {
        var (options, password) = Connection();
        var service = new PostgreSqlRewriteExecutionService();
        var result = await service.RunMeasuredAsync(options, password,
            "SELECT current_setting('transaction_read_only') = 'on' AND current_setting('transaction_isolation') = 'repeatable read' AS safe",
            "SELECT true AS safe", RewriteMeasurementPolicy.DefaultPairs);
        Assert.Equal(ResultCheckStatus.MatchingRows, result.ResultCheck.Status);
        using var cancellation = new CancellationTokenSource();
        var progress = new CapturedProgress(message =>
        {
            if (message == "Eredményazonosság ellenőrzése…") cancellation.CancelAfter(TimeSpan.FromMilliseconds(250));
        });
        const string slow = "SELECT 1 AS x FROM pg_sleep(5)";
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RunMeasuredAsync(options, password, slow, slow, 5, progress, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Contains("Eredményazonosság ellenőrzése…", progress.Messages);
        Assert.DoesNotContain("Bemelegítés: eredeti SQL…", progress.Messages);
        // A megszakított kapcsolat nem akadályozza a következő kérést.
        var next = await service.RunMeasuredAsync(options, password, "SELECT 1 AS x", "SELECT 1 AS x", RewriteMeasurementPolicy.DefaultPairs);
        Assert.Equal(ResultCheckStatus.MatchingRows, next.ResultCheck.Status);
    }

    [PostgreSqlMetadataFact]
    public async Task VerificationHasEnoughTimeForBothQueriesBeyondTheOldTenSecondLimit()
    {
        var (options, password) = Connection();
        // A két változat ellenőrzése együtt több mint 10 másodperc, a későbbi tervmérésekben nincs várakozás.
        const string source = "FROM pg_sleep(CASE WHEN current_setting('statement_timeout')='2min' THEN 5.2 ELSE 0 END)";
        var report = await new PostgreSqlRewriteExecutionService().RunMeasuredAsync(options, password,
            "SELECT current_setting('statement_timeout') AS budget " + source,
            "SELECT '2min'::text AS budget " + source, RewriteMeasurementPolicy.DefaultPairs);

        Assert.Equal(ResultCheckStatus.MatchingRows, report.ResultCheck.Status);
        Assert.Equal(1L, report.ResultCheck.OriginalRows);
        Assert.Equal(1L, report.ResultCheck.SuggestedRows);
        Assert.Equal(5, report.Benchmark.Samples.Count);
    }

    [PostgreSqlMetadataFact]
    public async Task OriginalWarmupCanExceedTheOldTenSecondLimit()
    {
        var (options, password) = Connection();
        var warmup = new Stopwatch();
        var progress = new CapturedProgress(message =>
        {
            if (message == "Bemelegítés: eredeti SQL…") warmup.Start();
            if (message == "Bemelegítés: javasolt SQL…") warmup.Stop();
        });
        // Csak az első EXPLAIN várakozik; a jelző tranzakción belüli beállítás, táblát nem módosít.
        const string original = """
            SELECT 1 AS x
            FROM pg_sleep(CASE
                WHEN current_query() NOT LIKE 'EXPLAIN %' THEN 0
                WHEN current_setting('spv_test.warmed', true) = 'yes' THEN 0
                ELSE CASE WHEN set_config('spv_test.warmed', 'yes', true) = 'yes' THEN 10.2 ELSE 0 END
            END)
            """;

        var report = await new PostgreSqlRewriteExecutionService().RunMeasuredAsync(options, password, original, "SELECT 1 AS x", 3, progress);

        Assert.True(warmup.Elapsed >= TimeSpan.FromSeconds(10), $"A bemelegítés túl rövid volt: {warmup.Elapsed}.");
        Assert.Equal(ResultCheckStatus.MatchingRows, report.ResultCheck.Status);
        Assert.Equal(1L, report.ResultCheck.OriginalRows);
        Assert.Equal(3, report.Benchmark.Samples.Count);
    }

    [PostgreSqlMetadataFact]
    public async Task WarmupTimeoutPreservesCompletedVerificationWithoutAuthorizingRoutineApply()
    {
        var (options, password) = Connection();
        var service = new PostgreSqlRewriteExecutionService(new RewriteMeasurementLimits(resultCheckTimeoutMilliseconds: 5_000, planTimeoutMilliseconds: 50));
        const string sql = "SELECT 1 AS x FROM pg_sleep(CASE WHEN current_query() LIKE 'EXPLAIN %' THEN 0.2 ELSE 0 END)";

        var error = await Assert.ThrowsAsync<RewriteExecutionException>(() => service.RunMeasuredAsync(options, password, sql, sql, RewriteMeasurementPolicy.DefaultPairs));

        Assert.True(error.TimedOut);
        Assert.Equal("57014", error.SqlState);
        Assert.Contains("Az eredeti SELECT bemelegítése", error.Message);
        var check = Assert.IsType<QueryResultCheck>(error.ResultCheck);
        Assert.Equal(ResultCheckStatus.MatchingRows, check.Status);
        Assert.Equal(1L, check.OriginalRows);
        Assert.Equal(1L, check.SuggestedRows);
        var routineReport = new RoutineTestReport("request", [new("Próba", check, null, error.Message) { SqlNumber = 1 }],
            DateTimeOffset.UtcNow, "test", "");
        Assert.False(routineReport.Completed);
        Assert.False(routineReport.CanApply);
        // A megszakadt bemelegítés után is használható a következő mérés.
        var next = await new PostgreSqlRewriteExecutionService().RunMeasuredAsync(options, password, "SELECT 1 AS x", "SELECT 1 AS x", RewriteMeasurementPolicy.DefaultPairs);
        Assert.Equal(ResultCheckStatus.MatchingRows, next.ResultCheck.Status);
    }

    [PostgreSqlMetadataFact]
    public async Task WarmupCancellationRemainsCallerCancellation()
    {
        var (options, password) = Connection();
        using var cancellation = new CancellationTokenSource();
        var progress = new CapturedProgress(message =>
        {
            if (message == "Bemelegítés: eredeti SQL…") cancellation.CancelAfter(TimeSpan.FromMilliseconds(100));
        });
        const string sql = "SELECT 1 AS x FROM pg_sleep(CASE WHEN current_query() LIKE 'EXPLAIN %' THEN 5 ELSE 0 END)";

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgreSqlRewriteExecutionService()
            .RunMeasuredAsync(options, password, sql, sql, 5, progress, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Contains("Bemelegítés: eredeti SQL…", progress.Messages);
        Assert.DoesNotContain("Bemelegítés: javasolt SQL…", progress.Messages);
    }

    [PostgreSqlMetadataFact]
    public async Task ServerVerificationTimeoutKeepsMeasurementUsableButCannotAuthorizeRoutineApply()
    {
        var (options, password) = Connection();
        var service = new PostgreSqlRewriteExecutionService(resultCheckTimeoutMilliseconds: 250);
        // Az EXPLAIN külön ellenőrzi a visszaállított korlátot; hibás visszaállításkor nullával osztás történne.
        const string sql = """
            SELECT 1 / CASE WHEN current_query() LIKE 'EXPLAIN %'
                THEN (current_setting('statement_timeout')='1min')::int ELSE 1 END AS x
            FROM pg_sleep(0.18)
            """;

        var report = await service.RunMeasuredAsync(options, password, sql, sql, RewriteMeasurementPolicy.DefaultPairs);

        Assert.Equal(ResultCheckStatus.Inconclusive, report.ResultCheck.Status);
        Assert.Contains("időkorlát", report.ResultCheck.Message);
        Assert.Equal(5, report.Benchmark.Samples.Count);
        Assert.Single(new PostgreSqlPlanService().ParsePlans(report.OriginalPlanJson));
        Assert.Single(new PostgreSqlPlanService().ParsePlans(report.SuggestedPlanJson));
        var routineReport = new RoutineTestReport("request", [new("Próba", report.ResultCheck, report.Benchmark, "") { SqlNumber = 1 }],
            DateTimeOffset.UtcNow, "test", "");
        Assert.True(routineReport.Completed);
        Assert.False(routineReport.CanApply);
    }

    [PostgreSqlMetadataFact]
    public async Task VerificationServerErrorIncludesPhaseAndPreservesTheUnderlyingCause()
    {
        var (options, password) = Connection();

        var error = await Assert.ThrowsAsync<RewriteExecutionException>(() => new PostgreSqlRewriteExecutionService()
            .RunMeasuredAsync(options, password, "SELECT 1/0 AS x", "SELECT 1 AS x", RewriteMeasurementPolicy.DefaultPairs));

        Assert.Equal("22012", error.SqlState);
        Assert.False(error.TimedOut);
        Assert.Contains("Az eredményegyezés ellenőrzése", error.Message);
        Assert.Equal("22012", Assert.IsType<PostgresException>(error.InnerException).SqlState);
        Assert.Null(error.ResultCheck);
    }

    private static (DatabaseConnectionOptions Options, string Password) Connection()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        return (new()
        {
            Host = builder.Host!,
            Port = builder.Port,
            Database = builder.Database!,
            Username = builder.Username!,
            Schema = "public",
            TlsMode = DatabaseTlsMode.Disable
        }, builder.Password ?? "");
    }
}
