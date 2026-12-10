using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class FormattedDateRewriteTests
{
    [Theory]
    [InlineData("YYYY", "2024", "2025-01-01", "2023-01-01 BC")]
    [InlineData("YYYY-MM", "2024-12", "2025-01-01", "2023-01-01 BC")]
    [InlineData("YYYY-MM-DD", "2024-01-31", "2024-02-01", "2024-02-01 BC")]
    [InlineData("YYYY-MM-DD", "0001-02-28", "0001-03-01", "0001-02-29 BC")]
    [InlineData("YYYY-MM-DD", "0004-02-28", "0004-02-29", "0004-03-01 BC")]
    [InlineData("YYYY-MM-DD", "0001-12-31", "0002-01-01", "0001-01-01")]
    public void RangesKeepBothErasAndTheirOwnCalendar(string format, string value, string adEnd, string bcEnd)
    {
        string sql = $"SELECT e.id FROM lab.events e WHERE to_char(e.ts,'{format}')='{value}'";
        var result = Assert.Single(new FormattedDateRangeRewriteRule().Suggest(sql));
        Assert.DoesNotContain("to_char", result.SuggestedSql);
        Assert.Contains("OR", result.SuggestedSql);
        Assert.Contains(adEnd, result.SuggestedSql);
        Assert.Contains(bcEnd, result.SuggestedSql);
        Assert.Equal(RewriteTypeRequirement.Timestamp, result.MetadataRequirement!.Type);
        Assert.Equal(new DatabaseColumnReference("lab", "events", "ts"), result.MetadataRequirement.Column);
        Assert.Single(new FormattedDateRangeRewriteRule().Suggest($"SELECT e.id FROM lab.events e WHERE '{value}'=pg_catalog.to_char(e.ts,'{format}')"));
    }

    [Theory]
    [InlineData("2024-02-29", false)]
    [InlineData("0001-02-29", true)]
    public void LeapDayCanExistInOnlyOneEra(string day, bool bc)
    {
        var result = Assert.Single(new FormattedDateRangeRewriteRule().Suggest($"SELECT id FROM events WHERE to_char(ts,'YYYY-MM-DD')='{day}'"));
        Assert.DoesNotContain("OR", result.SuggestedSql);
        Assert.Equal(bc, result.SuggestedSql.Contains(" BC"));
    }

    [Theory]
    [InlineData("NOT(to_char(ts,'YYYY')='2024')")]
    [InlineData("NOT(id=1 OR to_char(ts,'YYYY')='2024')")]
    [InlineData("to_char(ts,'YYYY') <> '2024'")]
    [InlineData("to_char(ts,'YYYY') > '2024'")]
    [InlineData("to_char(ts,'YYYY') = $1")]
    [InlineData("to_char(ts,'YYYY') = NULL")]
    [InlineData("to_char(ts,'YYYY') = '2024'::text")]
    [InlineData("to_char(ts,'YYYY') COLLATE \"C\" = '2024'")]
    [InlineData("to_char(ts,'YYYY' COLLATE \"C\") = '2024'")]
    [InlineData("to_char(ts,'YYYY') = '2024' COLLATE \"C\"")]
    [InlineData("to_char(ts,'YYYY') = '4713'")]
    [InlineData("to_char(ts,'YYYY') = '0000'")]
    [InlineData("to_char(ts,'YYYY') = '024'")]
    [InlineData("to_char(ts,'YYYY') = '2024 '")]
    [InlineData("to_char(ts,'YYYY-MM') = '2024-13'")]
    [InlineData("to_char(ts,'YYYY-MM-DD') = '2023-02-29'")]
    [InlineData("to_char(ts,'YYYY-MM-DD') = '2024/01/01'")]
    [InlineData("to_char(ts,'YYYY-MM-DD') = '2024-02-30'")]
    [InlineData("to_char(ts,'DD.MM.YYYY') = '01.01.2024'")]
    [InlineData("to_char(ts,'IYYY-MM-DD') = '2024-01-01'")]
    [InlineData("to_char(ts AT TIME ZONE 'UTC','YYYY') = '2024'")]
    [InlineData("custom.to_char(ts,'YYYY') = '2024'")]
    public void UnsupportedShapesAreLeftAlone(string predicate)
        => Assert.Empty(new FormattedDateRangeRewriteRule().Suggest("SELECT * FROM events WHERE " + predicate));

    [Fact]
    public void CombinedPipelineIncludesFormattingAndOtherChangesWithoutEnteringNot()
    {
        const string sql = "SELECT id FROM lab.events WHERE to_char(ts,'YYYY-MM')='2024-01' AND id+10>100 AND NOT(to_char(other_ts,'YYYY')='2025')";
        var result = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(sql)!;
        Assert.Equal(2, result.AppliedSteps.Count);
        Assert.Contains(result.AppliedSteps, step => step.RuleId == FormattedDateRangeRewriteRule.Id);
        Assert.Contains("to_char(other_ts", result.SuggestedSql);
        Assert.DoesNotContain("to_char(ts", result.SuggestedSql);
    }

    [Theory]
    [InlineData("missing-service")]
    [InlineData("missing-column")]
    [InlineData("timeout")]
    [InlineData("date")]
    [InlineData("timestamptz")]
    [InlineData("domain")]
    [InlineData("timestamp")]
    public async Task PreflightRegeneratesRequirementsAndBlocksUnknownOrWrongTypes(string type)
    {
        const string sql = "SELECT id FROM lab.events WHERE to_char(ts,'YYYY-MM')='2024-01' AND id+1>5";
        var combined = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(sql)!;
        // A mentett javaslatból hiányzó metaadat-feltétel nem kerülheti meg az ellenőrzést.
        combined = combined with { AppliedSteps = combined.AppliedSteps.Select(s => s with { MetadataRequirement = null }).ToArray() };
        var explain = new FakeExplain();
        var service = new SqlRewriteComparisonService(explain, new SqlAnalysisService([]), new PlanAnalysisService([]),
            type == "missing-service" ? null : new FakeMetadata(type));
        if (type == "timestamp")
        {
            await service.CompareAsync(RelationalRewriteTests.Original(sql), combined, RelationalRewriteTests.Options(), "", false);
            Assert.Equal(1, explain.Calls);
        }
        else
        {
            await Assert.ThrowsAsync<RewriteMetadataException>(() => service.CompareAsync(RelationalRewriteTests.Original(sql), combined, RelationalRewriteTests.Options(), "", false));
            Assert.Equal(0, explain.Calls);
        }
    }

    [PostgreSqlMetadataFact]
    public async Task LiveCalendarBoundariesNullInfinityAndBooleanContextsPreserveRows()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        // A munkamenethez kötött tábla elkülöníti a tesztadatokat a többi adatbázisos teszttől.
        await using (var setup = new NpgsqlCommand("""
            CREATE TEMP TABLE formatted_date_events(id int GENERATED ALWAYS AS IDENTITY, ts timestamp);
            INSERT INTO formatted_date_events(ts) VALUES
                (NULL), ('infinity'), ('-infinity'),
                ('2024-02-28 23:59:59.999999'), ('2024-02-29'), ('2024-02-29 23:59:59.999999'), ('2024-03-01'),
                ('2024-02-28 23:59:59.999999 BC'), ('2024-03-01 BC'),
                ('2024-01-01'), ('2024-01-01 BC'), ('2024-12-31 23:59:59.999999'), ('2024-12-31 23:59:59.999999 BC'),
                ('2023-01-01 BC'), ('2025-01-01'),
                ('0001-02-28'), ('0001-02-28 BC'), ('0001-02-29 BC'), ('0001-03-01'), ('0001-03-01 BC'),
                ('0004-02-28'), ('0004-02-29'), ('0004-02-28 BC'), ('0004-03-01 BC'),
                ('0001-12-31 23:59:59.999999 BC'), ('0001-01-01'), ('0001-12-31'), ('0002-01-01'),
                ('4712-01-01 BC'), ('4712-12-31 23:59:59.999999 BC'), ('4711-01-01 BC');
            """, connection))
            await setup.ExecuteNonQueryAsync();
        foreach (var zone in new[] { "UTC", "Europe/Budapest", "America/New_York" })
        {
            await using var timezone = new NpgsqlCommand($"SET TIME ZONE '{zone}'", connection);
            await timezone.ExecuteNonQueryAsync();
            foreach (var (format, value) in new[]
            {
                ("YYYY", "2024"), ("YYYY", "0001"), ("YYYY", "4712"),
                ("YYYY-MM", "2024-02"), ("YYYY-MM", "2024-12"), ("YYYY-MM", "0001-02"), ("YYYY-MM", "0001-12"),
                ("YYYY-MM-DD", "2024-02-29"), ("YYYY-MM-DD", "0001-02-28"), ("YYYY-MM-DD", "0001-02-29"),
                ("YYYY-MM-DD", "0004-02-28"), ("YYYY-MM-DD", "0001-12-31"), ("YYYY-MM-DD", "4712-12-31")
            })
            {
                string predicate = $"to_char(ts,'{format}')='{value}'";
                foreach (string condition in new[] { predicate, $"({predicate}) OR id=1", $"({predicate}) AND id>1" })
                {
                    string original = "SELECT id FROM formatted_date_events WHERE " + condition;
                    string changed = Assert.Single(new FormattedDateRangeRewriteRule().Suggest(original)).SuggestedSql;
                    await using var equal = new NpgsqlCommand($"SELECT count(*) FROM ((({original}) EXCEPT ALL ({changed})) UNION ALL (({changed}) EXCEPT ALL ({original}))) differences", connection);
                    Assert.Equal(0L, (long)(await equal.ExecuteScalarAsync())!);
                }
            }
        }
    }

    private sealed class FakeMetadata(string type) : IDatabaseMetadataService
    {
        public Task<DatabaseColumnMetadata?> GetColumnAsync(DatabaseConnectionOptions options, string password, DatabaseColumnReference column, CancellationToken cancellationToken = default)
            => column.Column == "id" ? Task.FromResult<DatabaseColumnMetadata?>(new("lab", "events", "id", "pg_catalog", "int4", "integer", false, false)) :
                type == "timeout" ? Task.FromException<DatabaseColumnMetadata?>(new TimeoutException()) :
                Task.FromResult(type == "missing-column" ? null : new DatabaseColumnMetadata("lab", "events", "ts", "pg_catalog", type == "domain" ? "timestamp" : type, type, type == "domain", true));
    }
    private sealed class FakeExplain : IDatabaseExplainService
    {
        public int Calls { get; private set; }
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult("[{\"Plan\":{\"Node Type\":\"Result\"}}]");
        }
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
            => GetEstimatedPlanAsync(options, password, sql, cancellationToken);
    }
}
