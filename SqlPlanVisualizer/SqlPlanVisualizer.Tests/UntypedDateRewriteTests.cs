using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class UntypedDateRewriteTests
{
    [Theory]
    [InlineData("=", false)]
    [InlineData("<>", false)]
    [InlineData("<", false)]
    [InlineData("<=", false)]
    [InlineData(">", false)]
    [InlineData(">=", false)]
    [InlineData("=", true)]
    [InlineData("<>", true)]
    [InlineData("<", true)]
    [InlineData("<=", true)]
    [InlineData(">", true)]
    [InlineData(">=", true)]
    public void IsoLiteralsKeepTypedRewriteAndMetadata(string op, bool reversed)
    {
        foreach (var (rule, expression, type, requirement) in new (ISqlRewriteRule, string, string, RewriteTypeRequirement)[]
        {
            (new DateCastRangeRewriteRule(), "e.ts::date", "DATE", RewriteTypeRequirement.DateTimestampOrTimestampTz),
            (new DateTruncRangeRewriteRule(), "date_trunc('day',e.ts)", "TIMESTAMP", RewriteTypeRequirement.Timestamp)
        })
        {
            string predicate = reversed ? $"'2024-02-29' {op} {expression}" : $"{expression} {op} '2024-02-29'";
            string sql = "SELECT id FROM lab.events e WHERE " + predicate;
            var actual = Assert.Single(rule.Suggest(sql));
            var typed = Assert.Single(rule.Suggest(sql.Replace("'2024-02-29'", type + " '2024-02-29'")));
            Assert.Equal(typed.SuggestedSql, actual.SuggestedSql);
            Assert.Equal(requirement, actual.MetadataRequirement!.Type);
            Assert.Equal(new DatabaseColumnReference("lab", "events", "ts"), actual.MetadataRequirement.Column);
        }
    }

    [Theory]
    [InlineData("CAST(ts AS date) BETWEEN '2024-02-28' AND '2024-02-29'")]
    [InlineData("date(ts) BETWEEN DATE '2024-02-28' AND '2024-02-29'")]
    [InlineData("pg_catalog.date(ts) BETWEEN '2024-02-28' AND DATE '2024-02-29'")]
    public void DateBetweenUsesFollowingDayAsExclusiveUpperBound(string predicate)
    {
        var result = Assert.Single(new DateCastRangeRewriteRule().Suggest("SELECT id FROM events WHERE " + predicate));
        Assert.Contains("ts >= '2024-02-28'::date", result.SuggestedSql);
        Assert.Contains("ts < '2024-03-01'::date", result.SuggestedSql);
    }

    [Theory]
    [InlineData("second", "2024-02-29 12:34:56", "2024-02-29 12:34:57")]
    [InlineData("second", "2024-02-29T12:34:56.000000", "2024-02-29 12:34:57")]
    [InlineData("minute", "2024-02-29T12:34:00", "2024-02-29 12:35:00")]
    [InlineData("hour", "2024-02-29 12:00:00", "2024-02-29 13:00:00")]
    public void UntypedTimestampRequiresAlignedBoundary(string part, string value, string end)
    {
        var result = Assert.Single(new DateTruncRangeRewriteRule().Suggest($"SELECT id FROM events WHERE date_trunc('{part}',ts) = '{value}'"));
        Assert.Contains(end, result.SuggestedSql);
        Assert.Equal(RewriteTypeRequirement.Timestamp, result.MetadataRequirement!.Type);
    }

    [Theory]
    [InlineData("'01/02/2024'")]
    [InlineData("'2024/01/02'")]
    [InlineData("'2024-2-01'")]
    [InlineData("'2024-02-30'")]
    [InlineData("'2024-01-01 BC'")]
    [InlineData("'0000-01-01'")]
    [InlineData("'infinity'")]
    [InlineData("'-infinity'")]
    [InlineData("'today'")]
    [InlineData("'2024-01-01Z'")]
    [InlineData("'2024-01-01 00:00:00+01'")]
    [InlineData("'2024-01-01 00:00:00 UTC'")]
    [InlineData("'2024-01-01'::text")]
    [InlineData("'2024-01-01'::timestamptz")]
    [InlineData("'2024-01-01'::custom.date")]
    [InlineData("'2024-01-01'::date[]")]
    [InlineData("NULL")]
    [InlineData("$1")]
    public void AmbiguousOrExplicitlyDifferentTypesAreNotRewritten(string boundary)
    {
        Assert.Empty(new DateCastRangeRewriteRule().Suggest($"SELECT id FROM events WHERE ts::date = {boundary}"));
        Assert.Empty(new DateTruncRangeRewriteRule().Suggest($"SELECT id FROM events WHERE date_trunc('day',ts) = {boundary}"));
    }

    [Theory]
    [InlineData("date_trunc('month',ts) = '2024-01-02'")]
    [InlineData("date_trunc('day',ts) = '2024-01-01 12:00:00'")]
    [InlineData("date_trunc('second',ts) = '2024-01-01 00:00:00.000001'")]
    [InlineData("date_trunc('second',ts) = '2024-01-01 00:00:00.0000001'")]
    [InlineData("date_trunc('hour',ts) = DATE '2024-01-01 12:00:00'")]
    [InlineData("date_trunc('day',ts) = '9999-12-31'")]
    [InlineData("date_trunc('day',ts) = TIMESTAMP(0) '2024-01-01'")]
    [InlineData("date_trunc('day',ts,'UTC') = '2024-01-01'")]
    [InlineData("custom.date_trunc('day',ts) = '2024-01-01'")]
    public void UnsupportedTimestampShapeDoesNotWidenTheRule(string predicate)
        => Assert.Empty(new DateTruncRangeRewriteRule().Suggest("SELECT id FROM events WHERE " + predicate));

    [Theory]
    [InlineData("timestamp", false)]
    [InlineData("timestamp", true)]
    [InlineData("timestamptz", false)]
    [InlineData("date", false)]
    public async Task UntypedTruncBoundaryStillRequiresBuiltinTimestamp(string type, bool domain)
    {
        const string sql = "SELECT id FROM lab.events WHERE date_trunc('day',ts) = '2024-02-29'";
        var result = Assert.Single(new DateTruncRangeRewriteRule().Suggest(sql));
        var service = new SqlRewriteComparisonService(null!, new SqlAnalysisService([]), new PlanAnalysisService([]), new Metadata(type, domain));
        var check = await service.CheckMetadataAsync(RelationalRewriteTests.Original(sql), result, RelationalRewriteTests.Options(), "");
        Assert.Equal(type != "timestamp" || domain, check.BlocksExecution);
    }

    [PostgreSqlMetadataFact]
    public async Task LiveIsoRangesPreserveRowsAcrossDateStylesTimeZonesAndBoundaries()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await Execute(connection, """
            CREATE TEMP TABLE untyped_date_events(id int GENERATED ALWAYS AS IDENTITY, ts timestamp, d date, tz timestamptz);
            INSERT INTO untyped_date_events(ts)
            SELECT boundary + delta FROM
                (VALUES (TIMESTAMP '2024-01-01'), (TIMESTAMP '2024-02-29'), (TIMESTAMP '2024-03-01'),
                    (TIMESTAMP '2024-03-25'), (TIMESTAMP '2024-03-31'), (TIMESTAMP '2024-03-31 01:00:00'),
                    (TIMESTAMP '2024-03-31 01:59:00'), (TIMESTAMP '2024-03-31 01:59:59'),
                    (TIMESTAMP '2024-04-01'), (TIMESTAMP '2024-11-03'), (TIMESTAMP '2025-01-01')) b(boundary)
            CROSS JOIN (VALUES (INTERVAL '-1 microsecond'), (INTERVAL '0'), (INTERVAL '1 microsecond'),
                (INTERVAL '1 hour'), (INTERVAL '1 day')) offsets(delta);
            INSERT INTO untyped_date_events(ts) VALUES (NULL), ('infinity'), ('-infinity');
            UPDATE untyped_date_events SET d=ts::date, tz=ts AT TIME ZONE 'UTC';
            """);
        foreach (var (dateStyle, zone) in new[] { ("ISO, MDY", "UTC"), ("SQL, DMY", "Europe/Budapest"), ("German, DMY", "America/New_York") })
        {
            await Execute(connection, $"SET DateStyle TO '{dateStyle}'; SET TIME ZONE '{zone}';");
            foreach (string op in new[] { "=", "<>", "<", "<=", ">", ">=" })
            {
                foreach (string column in new[] { "ts", "d", "tz" })
                    foreach (string day in new[] { "2024-02-29", "2024-03-31", "2024-11-03" })
                        await Compare(connection, new DateCastRangeRewriteRule(), $"{column}::date {op} '{day}'");
                foreach (var (part, boundary) in new[]
                {
                    ("second", "2024-03-31T01:59:59"), ("minute", "2024-03-31 01:59:00"), ("hour", "2024-03-31 01:00:00"),
                    ("day", "2024-03-31"), ("week", "2024-03-25"), ("month", "2024-03-01"), ("quarter", "2024-04-01"), ("year", "2024-01-01")
                })
                    await Compare(connection, new DateTruncRangeRewriteRule(), $"date_trunc('{part}',ts) {op} '{boundary}'");
            }
            await Compare(connection, new DateCastRangeRewriteRule(), "ts::date BETWEEN '2024-02-29' AND '2024-03-31'");
            await Compare(connection, new DateCastRangeRewriteRule(), "'2024-02-29' = ts::date");
            await Compare(connection, new DateTruncRangeRewriteRule(), "'2024-03-31' > date_trunc('day',ts)");
            await Compare(connection, new DateTruncRangeRewriteRule(), "NOT (date_trunc('month',ts) = '2024-03-01')");
        }
    }

    private static async Task Compare(NpgsqlConnection connection, ISqlRewriteRule rule, string predicate)
    {
        string original = "SELECT id FROM untyped_date_events WHERE " + predicate;
        string changed = Assert.Single(rule.Suggest(original)).SuggestedSql;
        await using var comparison = new NpgsqlCommand($"SELECT count(*) FROM ((({original}) EXCEPT ALL ({changed})) UNION ALL (({changed}) EXCEPT ALL ({original}))) differences", connection);
        Assert.Equal(0L, (long)(await comparison.ExecuteScalarAsync())!);
    }
    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
    private sealed class Metadata(string type, bool domain) : IDatabaseMetadataService
    {
        public Task<DatabaseColumnMetadata?> GetColumnAsync(DatabaseConnectionOptions options, string password, DatabaseColumnReference column, CancellationToken cancellationToken = default)
            => Task.FromResult<DatabaseColumnMetadata?>(new("lab", "events", "ts", "pg_catalog", type, type, domain, true));
    }
}
