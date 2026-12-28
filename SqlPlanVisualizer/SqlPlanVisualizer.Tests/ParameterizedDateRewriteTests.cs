using PgSqlParser;
using System.Text.Json;
using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class ParameterizedDateRewriteTests
{
    [Theory]
    [InlineData("date_trunc('month', ts) = $1::timestamp", "DATE_TRUNC_RANGE_REWRITE")]
    [InlineData("$1::date = date_trunc('day', ts)", "DATE_TRUNC_RANGE_REWRITE")]
    public void KnownParameterTypesProduceGuardedRanges(string predicate, string rule)
    {
        var suggestion = Assert.Single(Rule(rule).Suggest("SELECT id FROM lab.events WHERE " + predicate));
        Assert.Equal(rule, suggestion.RuleId);
        Assert.Equal(new DatabaseColumnReference("lab", "events", "ts"), suggestion.MetadataRequirement!.Column);
        Assert.Contains("CASE", suggestion.SuggestedSql);
        Assert.Contains("$1", suggestion.SuggestedSql);
        Assert.Contains("ELSE", suggestion.SuggestedSql);
        Assert.Empty(Rule(rule).Suggest(suggestion.SuggestedSql)); // A tartalék feltételt nem írjuk át újra és újra.
    }

    [Theory]
    [InlineData("extract(year FROM ts) = $1::integer")]
    [InlineData("$1::smallint <= pg_catalog.date_part('year', ts)")]
    public void KnownYearParametersProduceDirectRanges(string predicate)
    {
        var rule = new YearRangeRewriteRule();
        var suggestion = Assert.Single(rule.Suggest("SELECT id FROM lab.events WHERE " + predicate));
        Assert.Equal(new DatabaseColumnReference("lab", "events", "ts"), suggestion.MetadataRequirement!.Column);
        Assert.Contains("make_date", suggestion.SuggestedSql);
        Assert.Contains("$1", suggestion.SuggestedSql);
        Assert.DoesNotContain("CASE", suggestion.SuggestedSql);
        Assert.DoesNotContain("GREATEST", suggestion.SuggestedSql);
        Assert.DoesNotContain("LEAST", suggestion.SuggestedSql);
        Assert.Contains("1–9998", suggestion.Preconditions);
        Assert.Empty(rule.Suggest(suggestion.SuggestedSql));
    }

    [Theory]
    [InlineData("ts::date = $1::date")]
    [InlineData("CAST(ts AS date) >= $1::date")]
    [InlineData("pg_catalog.date(ts) BETWEEN DATE '2024-01-01' AND $1::date")]
    [InlineData("$1::date < date(ts)")]
    public void KnownDateParametersProduceDirectRanges(string predicate)
    {
        var rule = new DateCastRangeRewriteRule();
        var suggestion = Assert.Single(rule.Suggest("SELECT id FROM lab.events WHERE " + predicate));
        Assert.Equal("DATE_CAST_RANGE_REWRITE", suggestion.RuleId);
        Assert.Equal(new DatabaseColumnReference("lab", "events", "ts"), suggestion.MetadataRequirement!.Column);
        Assert.Contains("$1", suggestion.SuggestedSql);
        Assert.DoesNotContain("CASE", suggestion.SuggestedSql);
        Assert.DoesNotContain("GREATEST", suggestion.SuggestedSql);
        Assert.DoesNotContain("LEAST", suggestion.SuggestedSql);
        Assert.DoesNotContain("::timestamp", suggestion.SuggestedSql);
        Assert.Empty(rule.Suggest(suggestion.SuggestedSql));
    }

    [Theory]
    [InlineData("ts::date = $1")]
    [InlineData("ts::date = $1::timestamp")]
    [InlineData("ts::date = next_date()")]
    [InlineData("ts::date = p_date")]
    [InlineData("ts::date = $1::custom.date")]
    [InlineData("custom.date(ts) = $1::date")]
    [InlineData("date(ts) BETWEEN $1::date AND p_to")]
    [InlineData("date(ts) BETWEEN SYMMETRIC $1::date AND $2::date")]
    [InlineData("extract(year FROM ts) = $1")]
    [InlineData("extract(year FROM ts) = $1::numeric")]
    [InlineData("extract(year FROM ts) = $1::bigint")]
    [InlineData("extract(year FROM ts) = $1::custom.int4")]
    [InlineData("extract(month FROM ts) = $1::integer")]
    [InlineData("date_trunc('month',ts) = $1::timestamptz")]
    [InlineData("date_trunc('century',ts) = $1::timestamp")]
    public void UnknownOrUnsupportedParameterTypesAreNotGuessed(string predicate)
    {
        string sql = "SELECT id FROM lab.events WHERE " + predicate;
        Assert.Empty(new DateCastRangeRewriteRule().Suggest(sql));
        Assert.Empty(new YearRangeRewriteRule().Suggest(sql));
        Assert.Empty(new DateTruncRangeRewriteRule().Suggest(sql));
    }

    [Fact]
    public void DateBetweenUsesTheDayAfterTheInclusiveEnd()
    {
        var suggestion = Assert.Single(new DateCastRangeRewriteRule().Suggest(
            "SELECT id FROM lab.events WHERE date(ts) BETWEEN DATE '2024-02-28' AND DATE '2024-02-29'"));
        Assert.Contains("2024-03-01", suggestion.SuggestedSql);
        Assert.DoesNotContain("BETWEEN", suggestion.SuggestedSql);
        Assert.DoesNotContain("date(ts)", suggestion.SuggestedSql);
    }

    [Fact]
    public void CombinedRewriteKeepsParametersAndAllPredicateScopes()
    {
        const string sql = "SELECT id FROM lab.events WHERE date(ts) BETWEEN $1000000::date AND $1000001::date AND extract(year FROM other_ts)=$1000002::int4";
        var result = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(sql)!;
        Assert.Equal(2, result.AppliedSteps.Count);
        Assert.Contains("$1000000", result.SuggestedSql);
        Assert.Contains("$1000001", result.SuggestedSql);
        Assert.Contains("$1000002", result.SuggestedSql);
    }

    [Fact]
    public void PlpgsqlReportRewritesNestedDateParametersAndRetainsRoutineNames()
    {
        const string definition = """
            CREATE FUNCTION lab.date_report(p_date_from date, p_date_to date, p_year integer)
            RETURNS TABLE(customer_id bigint, total_orders bigint) LANGUAGE plpgsql STABLE AS $body$
            BEGIN
                -- This control flow must remain outside the SQL rewrite.
                IF p_date_from > p_date_to THEN RAISE EXCEPTION 'Invalid dates'; END IF;
                RETURN QUERY
                SELECT c.customer_id,
                    (SELECT count(*) FROM lab.orders o_count WHERE o_count.customer_id = c.customer_id
                     AND date(o_count.order_date) BETWEEN p_date_from AND p_date_to)
                FROM lab.customers c
                WHERE c.customer_id IN
                    (SELECT o_year.customer_id FROM lab.orders o_year WHERE extract(year FROM o_year.order_date) = p_year)
                ORDER BY c.customer_id;
            END;
            $body$;
            """;
        var plan = new RoutineOptimizationPlanner().Prepare(new(new(1, "lab", "date_report", "f", ""), definition));
        var change = Assert.Single(plan.Changes);
        Assert.Equal(2, change.Suggestion.AppliedSteps.Count);
        Assert.Contains(change.Suggestion.AppliedSteps, step => step.RuleId == "DATE_CAST_RANGE_REWRITE");
        Assert.Contains(change.Suggestion.AppliedSteps, step => step.RuleId == "YEAR_RANGE_REWRITE");
        foreach (string name in new[] { "p_date_from", "p_date_to", "p_year" })
            Assert.Contains(name, change.SuggestedSql);
        Assert.Contains("IF p_date_from > p_date_to THEN RAISE EXCEPTION 'Invalid dates'; END IF;", plan.ReplacementDefinition);
        Assert.Contains("-- This control flow must remain outside the SQL rewrite.", plan.ReplacementDefinition);
        Assert.DoesNotContain("$100000", plan.ReplacementDefinition);
        Assert.DoesNotContain("2024", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void SqlRoutineCanKeepPositionalTypedDateParameters()
    {
        const string definition = """
            CREATE FUNCTION lab.date_report(date, date) RETURNS SETOF bigint LANGUAGE sql STABLE AS $body$
                SELECT o.id FROM lab.orders o WHERE o.order_date::date BETWEEN $1 AND $2;
            $body$;
            """;
        var plan = new RoutineOptimizationPlanner().Prepare(new(new(2, "lab", "date_report", "f", ""), definition));
        var change = Assert.Single(plan.Changes);
        Assert.Contains("$1", change.SuggestedSql);
        Assert.Contains("$2", plan.ReplacementDefinition);
        Assert.DoesNotContain("CASE", change.SuggestedSql);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void DailySqlRoutineUsesTheParameterAsDirectDayBounds()
    {
        const string definition = """
            CREATE OR REPLACE FUNCTION szakdoga_lab.spv_demo_daily_orders(p_day date)
            RETURNS TABLE(order_id integer, customer_id integer, ordered_at timestamp without time zone, amount numeric, status text)
            LANGUAGE sql STABLE AS $function$
            SELECT o.id, o.customer_id, o.ordered_at, o.amount, o.status
            FROM szakdoga_lab.spv_demo_orders o
            WHERE o.ordered_at::date = p_day AND o.status = 'paid' AND o.amount >= 100
            ORDER BY o.ordered_at, o.id
            $function$;
            """;
        var plan = new RoutineOptimizationPlanner().Prepare(new(new(3, "szakdoga_lab", "spv_demo_daily_orders", "f", "p_day date"), definition));
        var change = Assert.Single(plan.Changes);
        Assert.Contains("o.ordered_at >= p_day::pg_catalog.date", change.SuggestedSql);
        var upper = PgSqlParser.Ast.Expression("o.ordered_at < (p_day::pg_catalog.date + 1)").AExpr;
        Assert.Contains(Parser.Parse(change.SuggestedSql).GetValueOrThrow().Descendants<A_Expr>(), e => e.EqualsIgnoringLocations(upper));
        Assert.Contains("o.status = 'paid'", change.SuggestedSql);
        Assert.Contains("o.amount >= 100", change.SuggestedSql);
        Assert.Contains("ORDER BY o.ordered_at, o.id", change.SuggestedSql);
        Assert.DoesNotContain("CASE", plan.ReplacementDefinition);
        Assert.DoesNotContain("GREATEST", plan.ReplacementDefinition);
        Assert.DoesNotContain("LEAST", plan.ReplacementDefinition);
        Assert.DoesNotContain("$100000", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [PostgreSqlMetadataFact]
    public async Task LiveFiniteDateParametersKeepNullLeapDayBcAndSupportedDst()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        foreach (string type in new[] { "date", "timestamp", "timestamptz" })
        {
            await connection.ExecuteTestSqlAsync($"""
                CREATE TEMP TABLE parameter_date_events(id int GENERATED ALWAYS AS IDENTITY, ts {type});
                INSERT INTO parameter_date_events(ts) VALUES
                    (NULL), ('infinity'), ('-infinity'), ('0001-01-01 BC'), ('0001-01-01'),
                    ('2023-12-31 23:59:59.999999'), ('2024-01-01'),
                    ('2024-02-28 23:59:59.999999'), ('2024-02-29'), ('2024-02-29 23:59:59.999999'), ('2024-03-01'),
                    ('2024-03-31 00:00:00+01'), ('2024-03-31 23:59:59.999999+02'), ('2024-04-01 00:00:00+02'),
                    ('2024-10-27 00:00:00+02'), ('2024-10-27 02:30:00+02'), ('2024-10-27 02:30:00+01'),
                    ('2024-12-31 23:59:59.999999'), ('2025-01-01'), ('9999-12-31');
                """);
            foreach (string zone in type == "timestamptz" ? new[] { "UTC", "Europe/Budapest", "America/New_York" } : new[] { "UTC" })
            {
                await connection.ExecuteTestSqlAsync($"SET TIME ZONE '{zone}'");
                foreach (string op in new[] { "=", "<>", "<", "<=", ">", ">=" })
                {
                    string predicate = $"date(ts) {op} $1::date";
                    string[] values = ["NULL", "'0001-01-01 BC'", "'2024-02-29'", "'2024-03-31'", "'2024-10-27'", "'9999-12-31'"];
                    await ComparePrepared(connection, new DateCastRangeRewriteRule(), predicate, "date", values);
                }
                await ComparePrepared(connection, new DateCastRangeRewriteRule(), "date(ts) BETWEEN $1::date AND $2::date", "date,date",
                    ["'2024-02-28','2024-02-29'",
                        "'2024-03-31','2024-03-31'",
                        "'2024-10-27','2024-10-27'",
                        "'2024-03-01','2024-02-28'",
                        "NULL,'2024-02-29'",
                        "'2024-02-29',NULL",
                        "'0001-01-01 BC','9999-12-31'"]);
            }
            await connection.ExecuteTestSqlAsync("DROP TABLE parameter_date_events");
        }
    }

    [PostgreSqlMetadataFact]
    public async Task DirectDateBoundsCanUseTheIndexInAGenericPreparedPlan()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteTestSqlAsync("""
            CREATE TEMP TABLE parameter_date_index_events(id integer, ts timestamp);
            CREATE INDEX parameter_date_index_events_ts_idx ON parameter_date_index_events(ts);
            INSERT INTO parameter_date_index_events VALUES (1, '2024-02-29 12:00:00'), (2, '2024-03-01 00:00:00');
            SET LOCAL plan_cache_mode = force_generic_plan;
            SET LOCAL enable_seqscan = off;
            SET LOCAL enable_bitmapscan = off;
            """);
        var suggestion = Assert.Single(new DateCastRangeRewriteRule().Suggest(
            "SELECT id FROM parameter_date_index_events WHERE ts::date = $1::date"));
        await connection.ExecuteTestSqlAsync("PREPARE parameter_date_index_check(date) AS " + suggestion.SuggestedSql);
        try
        {
            await using var command = new NpgsqlCommand("EXPLAIN (FORMAT JSON) EXECUTE parameter_date_index_check('2024-02-29')", connection);
            using var document = JsonDocument.Parse((string)(await command.ExecuteScalarAsync())!);
            JsonElement plan = document.RootElement[0].GetProperty("Plan");
            // Ez a két határ indexfeltételként való használhatóságát igazolja, nem az index minden adathalmaznál előnyös voltát.
            Assert.Equal("Index Scan", plan.GetProperty("Node Type").GetString());
            string condition = plan.GetProperty("Index Cond").GetString()!;
            Assert.Contains("ts >= $1", condition);
            Assert.Contains("ts < ($1 + 1)", condition);
            Assert.DoesNotContain("ts)::date", condition);
        }
        finally
        {
            await connection.ExecuteTestSqlAsync("DEALLOCATE parameter_date_index_check");
        }
    }

    [PostgreSqlMetadataFact]
    public async Task LiveYearParametersKeepSupportedYearsAndNullInBothPlanModes()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await connection.ExecuteTestSqlAsync("""
            CREATE TEMP TABLE parameter_date_events(id int GENERATED ALWAYS AS IDENTITY, ts timestamptz);
            INSERT INTO parameter_date_events(ts) VALUES (NULL), ('infinity'), ('-infinity'), ('0001-12-31 BC'), ('0001-01-01'),
                ('2023-12-31 23:59:59.999999+01'), ('2024-01-01 00:00:00+01'), ('2024-02-29'),
                ('2024-12-31 23:59:59.999999+01'), ('2025-01-01 00:00:00+01'), ('9999-01-01'), ('10000-01-01');
            """);
        foreach (string zone in new[] { "UTC", "Europe/Budapest" })
        {
            await connection.ExecuteTestSqlAsync($"SET TIME ZONE '{zone}'");
            foreach (string function in new[] { "extract(year FROM ts)", "date_part('year',ts)" })
                foreach (string op in new[] { "=", "<>", "<", "<=", ">", ">=" })
                    await ComparePrepared(connection, new YearRangeRewriteRule(), $"{function} {op} $1::int4", "integer",
                        ["NULL", "1", "2000", "2023", "2024", "2100", "9998"]);
        }
    }

    [PostgreSqlMetadataFact]
    public async Task DirectYearBoundsCanUseTheIndexInAGenericPreparedPlan()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteTestSqlAsync("""
            CREATE TEMP TABLE parameter_year_index_events(id integer, ts timestamp);
            CREATE INDEX ON parameter_year_index_events(ts);
            INSERT INTO parameter_year_index_events VALUES (1, '2024-02-29'), (2, '2025-01-01');
            SET LOCAL plan_cache_mode = force_generic_plan;
            SET LOCAL enable_seqscan = off;
            SET LOCAL enable_bitmapscan = off;
            """);
        var suggestion = Assert.Single(new YearRangeRewriteRule().Suggest(
            "SELECT id FROM parameter_year_index_events WHERE extract(year FROM ts) = $1::integer"));
        await connection.ExecuteTestSqlAsync("PREPARE parameter_year_index_check(integer) AS " + suggestion.SuggestedSql);
        try
        {
            await using var command = new NpgsqlCommand("EXPLAIN (FORMAT JSON) EXECUTE parameter_year_index_check(2024)", connection);
            using var document = JsonDocument.Parse((string)(await command.ExecuteScalarAsync())!);
            JsonElement plan = document.RootElement[0].GetProperty("Plan");
            Assert.Equal("Index Scan", plan.GetProperty("Node Type").GetString());
            string condition = plan.GetProperty("Index Cond").GetString()!;
            Assert.Contains("ts >= make_date($1, 1, 1)", condition);
            Assert.Contains("ts < make_date(($1 + 1), 1, 1)", condition);
            Assert.DoesNotContain("CASE", condition);
        }
        finally
        {
            await connection.ExecuteTestSqlAsync("DEALLOCATE parameter_year_index_check");
        }
    }

    [PostgreSqlMetadataFact]
    public async Task LiveDateTruncParametersKeepAlignmentAndSafeFallbacks()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await connection.ExecuteTestSqlAsync("""
            CREATE TEMP TABLE parameter_date_events(id int GENERATED ALWAYS AS IDENTITY, ts timestamp);
            INSERT INTO parameter_date_events(ts) VALUES (NULL), ('infinity'), ('-infinity'), ('0001-01-01 BC'), ('0001-01-01'),
                ('2023-12-31 23:59:59.999999'), ('2024-01-01'), ('2024-02-29'), ('2024-02-29 12:34:56.123456'),
                ('2024-03-01'), ('2024-03-31 23:59:59.999999'), ('2024-04-01'), ('9999-12-31');
            """);
        foreach (string part in new[] { "second", "minute", "hour", "day", "week", "month", "quarter", "year" })
            foreach (string op in new[] { "=", "<>", "<", "<=", ">", ">=" })
            {
                await ComparePrepared(connection, new DateTruncRangeRewriteRule(), $"date_trunc('{part}',ts) {op} $1::timestamp", "timestamp",
                    ["NULL", "'infinity'", "'-infinity'", "'2024-01-01'", "'2024-02-29'", "'2024-02-29 12:34:56.123456'", "'9999-12-31'"]);
                await ComparePrepared(connection, new DateTruncRangeRewriteRule(), $"date_trunc('{part}',ts) {op} $1::date", "date",
                    ["NULL", "'infinity'", "'2024-01-01'", "'2024-02-29'", "'5874897-12-31'"]);
            }
    }

    private static async Task ComparePrepared(NpgsqlConnection connection, SqlPlanVisualizer.Core.Interfaces.ISqlRewriteRule rule,
        string predicate, string types, string[] arguments)
    {
        foreach (string condition in new[] { predicate, $"NOT ({predicate})" })
        {
            string original = "SELECT id FROM parameter_date_events WHERE " + condition;
            var suggestion = Assert.Single(rule.Suggest(original));
            string rewritten = suggestion.SuggestedSql;
            if (rule is DateCastRangeRewriteRule)
            {
                Assert.Equal("DATE_CAST_RANGE_REWRITE", suggestion.RuleId);
                Assert.Contains("$1", rewritten);
                Assert.DoesNotContain("CASE", rewritten);
                Assert.DoesNotContain("GREATEST", rewritten);
                Assert.DoesNotContain("LEAST", rewritten);
                Assert.DoesNotContain("::timestamp", rewritten);
                Assert.Empty(rule.Suggest(rewritten));
                Assert.Equal(new DatabaseColumnReference(null, "parameter_date_events", "ts"), suggestion.MetadataRequirement!.Column);
            }
            await connection.ExecuteTestSqlAsync($"PREPARE parameter_date_check({types}) AS " + PostgreSqlTestSql.RowDifferenceSql(original, rewritten));
            // A PL/pgSQL közös gyorsítótárazott és paraméterértékenként készített tervének is kezelnie kell a szélsőértékeket.
            foreach (string mode in new[] { "force_custom_plan", "force_generic_plan" })
            {
                await connection.ExecuteTestSqlAsync($"SET plan_cache_mode = {mode}");
                foreach (string argument in arguments)
                {
                    await using var query = new NpgsqlCommand($"EXECUTE parameter_date_check({argument})", connection);
                    Assert.Equal(0L, (long)(await query.ExecuteScalarAsync())!);
                }
            }
            await connection.ExecuteTestSqlAsync("DEALLOCATE parameter_date_check");
        }
    }


    private static SqlPlanVisualizer.Core.Interfaces.ISqlRewriteRule Rule(string name) => name switch
    {
        "YEAR_RANGE_REWRITE" => new YearRangeRewriteRule(),
        "DATE_TRUNC_RANGE_REWRITE" => new DateTruncRangeRewriteRule(),
        _ => new DateCastRangeRewriteRule()
    };
}
