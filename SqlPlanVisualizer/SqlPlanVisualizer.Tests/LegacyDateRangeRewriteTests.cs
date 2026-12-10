using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class LegacyDateRangeRewriteTests
{
    [Theory]
    [InlineData("=")]
    [InlineData("<>")]
    [InlineData("<")]
    [InlineData("<=")]
    [InlineData(">")]
    [InlineData(">=")]
    public void PreviouslyGeneratedGuardBecomesADirectRangeWithTheSameColumnMetadata(string op)
    {
        string sql = "SELECT o.id FROM lab.orders o WHERE " + LegacyComparison("o.ordered_at", "$1::pg_catalog.date", op);
        var rule = new DateCastRangeRewriteRule();
        var suggestion = Assert.Single(rule.Suggest(sql));
        Assert.Equal("DATE_CAST_RANGE_REWRITE", suggestion.RuleId);
        Assert.Equal(new DatabaseColumnReference("lab", "orders", "ordered_at"), suggestion.MetadataRequirement!.Column);
        Assert.DoesNotContain("CASE", suggestion.SuggestedSql);
        Assert.DoesNotContain("GREATEST", suggestion.SuggestedSql);
        Assert.DoesNotContain("LEAST", suggestion.SuggestedSql);
        Assert.Contains("$1", suggestion.SuggestedSql);
        Assert.Empty(rule.Suggest(suggestion.SuggestedSql));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void BetweenHandlesTwoParametersAndMixedLiteralBounds(bool literalStart, bool literalEnd)
    {
        string first = literalStart ? "DATE '2024-02-28'" : "$1::pg_catalog.date";
        string last = literalEnd ? "DATE '2024-02-29'" : "$2::pg_catalog.date";
        string lower = literalStart ? first : Clamp(first);
        string upper = literalEnd ? "DATE '2024-03-01'" : "(" + Clamp(last) + " + 1)";
        string[] guards = new[] { literalStart ? null : Guard(first), literalEnd ? null : Guard(last) }.OfType<string>().ToArray();
        string predicate = $"CASE WHEN {string.Join(" AND ", guards.Select(g => "(" + g + ")"))} THEN (o.ordered_at >= {lower} AND o.ordered_at < {upper}) ELSE date(o.ordered_at) BETWEEN {first} AND {last} END";
        var suggestion = Assert.Single(new DateCastRangeRewriteRule().Suggest("SELECT o.id FROM lab.orders o WHERE " + predicate));
        Assert.DoesNotContain("CASE", suggestion.SuggestedSql);
        Assert.DoesNotContain("GREATEST", suggestion.SuggestedSql);
        Assert.Contains("o.ordered_at >=", suggestion.SuggestedSql);
        Assert.Contains("o.ordered_at <", suggestion.SuggestedSql);
        if (literalEnd) Assert.Contains("2024-03-01", suggestion.SuggestedSql);
        else Assert.Contains("$2", suggestion.SuggestedSql);
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("plpgsql")]
    public void SavedDailyRoutineCanBeCollectedAgainWithoutChangingParametersOrSurroundingLogic(string language)
    {
        string query = "SELECT o.id FROM lab.orders o WHERE " + LegacyComparison("o.ordered_at", "p_day::pg_catalog.date", "=") +
            " AND o.status = 'paid' AND o.amount >= 100 ORDER BY o.ordered_at, o.id";
        string body = language == "sql" ? query : "BEGIN\n-- Keep this routine comment.\nIF p_day IS NULL THEN RETURN; END IF;\nRETURN QUERY " + query + ";\nEND;";
        string definition = $"CREATE OR REPLACE FUNCTION lab.daily_orders(p_day date) RETURNS SETOF integer LANGUAGE {language} STABLE AS $body${body}$body$";
        var source = new RoutineSource(new(1, "lab", "daily_orders", "f", "p_day date"), definition);
        var planner = new RoutineOptimizationPlanner();
        var plan = planner.Prepare(source);
        var change = Assert.Single(plan.Changes);
        Assert.Contains("p_day", change.SuggestedSql);
        Assert.Contains("o.ordered_at >=", change.SuggestedSql);
        Assert.Contains("o.ordered_at <", change.SuggestedSql);
        Assert.Contains("o.status = 'paid'", change.SuggestedSql);
        Assert.Contains("o.amount >= 100", change.SuggestedSql);
        Assert.Contains("ORDER BY o.ordered_at, o.id", change.SuggestedSql);
        Assert.Equal(new DatabaseColumnReference("lab", "orders", "ordered_at"), change.Suggestion.MetadataRequirement!.Column);
        Assert.DoesNotContain("CASE", plan.ReplacementDefinition);
        Assert.DoesNotContain("$100000", plan.ReplacementDefinition);
        if (language == "plpgsql")
        {
            Assert.Contains("-- Keep this routine comment.", plan.ReplacementDefinition);
            Assert.Contains("IF p_day IS NULL THEN RETURN; END IF;", plan.ReplacementDefinition);
        }
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
        Assert.Empty(planner.Prepare(source with { Definition = plan.ReplacementDefinition }).Changes);
    }

    [Fact]
    public void UnrelatedCaseExpressionRemainsUnchanged()
    {
        string sql = "SELECT CASE WHEN o.status = 'paid' THEN o.id ELSE 0 END AS label FROM lab.orders o WHERE " +
            LegacyComparison("o.ordered_at", "$1::pg_catalog.date", "=");
        var suggestion = Assert.Single(new DateCastRangeRewriteRule().Suggest(sql));
        Assert.Contains("CASE WHEN o.status = 'paid' THEN o.id ELSE 0 END AS label", suggestion.SuggestedSql);
        Assert.DoesNotContain("GREATEST", suggestion.SuggestedSql);
    }

    [Theory]
    [InlineData("0001-01-01", "1900-01-01")]
    [InlineData("BETWEEN", "NOT BETWEEN")]
    [InlineData("o.ordered_at >=", "o.ordered_at >")]
    [InlineData("+ 1", "+ 2")]
    [InlineData("ELSE o.ordered_at::date", "ELSE o.other_at::date")]
    [InlineData("ELSE o.ordered_at::date =", "ELSE o.ordered_at::date <>")]
    [InlineData("least($1::pg_catalog.date", "least($2::pg_catalog.date")]
    [InlineData("ELSE", "WHEN true THEN true ELSE")]
    public void SimilarButDifferentCaseIsNeverAssumedToBeOurOldRewrite(string before, string after)
    {
        string predicate = LegacyComparison("o.ordered_at", "$1::pg_catalog.date", "=");
        string changed = predicate.Replace(before, after, StringComparison.Ordinal);
        Assert.NotEqual(predicate, changed);
        Assert.Empty(new DateCastRangeRewriteRule().Suggest("SELECT o.id FROM lab.orders o WHERE " + changed));
    }

    [Fact]
    public void OtherGuardedRulesAndCasesWithNestedCustomLogicAreNotSimplified()
    {
        string year = Assert.Single(new YearRangeRewriteRule().Suggest("SELECT id FROM lab.orders WHERE extract(year FROM ordered_at) = $1::integer")).SuggestedSql;
        string trunc = Assert.Single(new DateTruncRangeRewriteRule().Suggest("SELECT id FROM lab.orders WHERE date_trunc('day', ordered_at) = $1::date")).SuggestedSql;
        var rule = new DateCastRangeRewriteRule();
        Assert.Empty(rule.Suggest(year));
        Assert.Empty(rule.Suggest(trunc));
        string nested = "SELECT o.id FROM lab.orders o WHERE CASE WHEN o.enabled THEN (" +
            LegacyComparison("o.ordered_at", "$1::pg_catalog.date", "=") + ") ELSE false END";
        Assert.Empty(rule.Suggest(nested));
    }

    [PostgreSqlMetadataFact]
    public async Task DatabaseSavedDefinitionIsRecognizedWithoutCallingTheRoutine()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        string schema = "legacy_date_" + Guid.NewGuid().ToString("N");
        string table = schema + ".orders";
        string body = "SELECT o.id FROM " + table + " o WHERE " + LegacyComparison("o.ordered_at", "p_day::pg_catalog.date", "=");
        await Execute(connection, $"CREATE SCHEMA {schema}; CREATE TABLE {table}(id integer, ordered_at timestamp); CREATE FUNCTION {schema}.daily_orders(p_day date) RETURNS SETOF integer LANGUAGE sql STABLE AS $body${body}$body$");
        await using var command = new NpgsqlCommand($"SELECT pg_get_functiondef('{schema}.daily_orders(date)'::regprocedure)", connection);
        string stored = (string)(await command.ExecuteScalarAsync())!;
        var plan = new RoutineOptimizationPlanner().Prepare(new(new(1, schema, "daily_orders", "f", "p_day date"), stored));
        var change = Assert.Single(plan.Changes);
        Assert.Equal(new DatabaseColumnReference(schema, "orders", "ordered_at"), change.Suggestion.MetadataRequirement!.Column);
        Assert.DoesNotContain("CASE", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [PostgreSqlMetadataFact]
    public async Task OldAndNewSelectsAgreeForFiniteDatesAndNullInBothPreparedPlanModes()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await Execute(connection, """
            CREATE TEMP TABLE legacy_date_events(id integer GENERATED ALWAYS AS IDENTITY, ts timestamp);
            INSERT INTO legacy_date_events(ts) VALUES (NULL), ('infinity'), ('-infinity'),
                ('0001-01-01 BC'), ('2024-02-28 23:59:59.999999'), ('2024-02-29'),
                ('2024-02-29 23:59:59.999999'), ('2024-03-01'), ('9999-12-31');
            """);
        foreach (string op in new[] { "=", "<>", "<", "<=", ">", ">=" })
        foreach (bool negate in new[] { false, true })
        {
            string predicate = LegacyComparison("ts", "$1::pg_catalog.date", op);
            string original = "SELECT id FROM legacy_date_events WHERE " + (negate ? "NOT (" + predicate + ")" : predicate);
            string rewritten = Assert.Single(new DateCastRangeRewriteRule().Suggest(original)).SuggestedSql;
            await Execute(connection, $"PREPARE legacy_date_check(date) AS SELECT count(*) FROM ((({original}) EXCEPT ALL ({rewritten})) UNION ALL (({rewritten}) EXCEPT ALL ({original}))) differences");
            foreach (string mode in new[] { "force_custom_plan", "force_generic_plan" })
            {
                await Execute(connection, "SET plan_cache_mode = " + mode);
                foreach (string argument in new[] { "NULL", "'0001-01-01 BC'", "'2024-02-29'", "'2024-03-01'", "'9999-12-31'" })
                {
                    await using var comparison = new NpgsqlCommand($"EXECUTE legacy_date_check({argument})", connection);
                    Assert.Equal(0L, (long)(await comparison.ExecuteScalarAsync())!);
                }
            }
            await Execute(connection, "DEALLOCATE legacy_date_check");
        }
    }

    // Fixtures reproduce the output of the previous generator; these are not general CASE simplification rules.
    private static string LegacyComparison(string column, string parameter, string op)
    {
        string lower = Clamp(parameter), upper = "(" + lower + " + 1)";
        string range = op switch
        {
            "=" => $"{column} >= {lower} AND {column} < {upper}",
            "<>" => $"{column} < {lower} OR {column} >= {upper}",
            ">=" => $"{column} >= {lower}",
            ">" => $"{column} >= {upper}",
            "<" => $"{column} < {lower}",
            _ => $"{column} < {upper}"
        };
        return $"CASE WHEN ({Guard(parameter)}) THEN ({range}) ELSE {column}::date {op} {parameter} END";
    }
    private static string Clamp(string parameter) => $"greatest(DATE '0001-01-01', least({parameter}, DATE '9998-12-31'))";
    private static string Guard(string parameter) => $"{parameter} BETWEEN DATE '0001-01-01' AND DATE '9998-12-31'";
    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
