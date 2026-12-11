using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class LegacyYearRangeRewriteTests
{
    [Theory]
    [InlineData("=")]
    [InlineData("<>")]
    [InlineData("<")]
    [InlineData("<=")]
    [InlineData(">")]
    [InlineData(">=")]
    public void PreviouslyGeneratedYearGuardBecomesADirectRangeAndRetainsMetadata(string op)
    {
        string sql = "SELECT o.id FROM lab.orders o WHERE " + LegacyComparison("o.ordered_at", "$1::pg_catalog.int4", op) +
            " ORDER BY o.id LIMIT $2::integer";
        var rule = new YearRangeRewriteRule();

        var suggestion = Assert.Single(rule.Suggest(sql));

        Assert.Equal(new DatabaseColumnReference("lab", "orders", "ordered_at"), suggestion.MetadataRequirement!.Column);
        Assert.DoesNotContain("CASE", suggestion.SuggestedSql);
        Assert.DoesNotContain("GREATEST", suggestion.SuggestedSql);
        Assert.DoesNotContain("LEAST", suggestion.SuggestedSql);
        Assert.Contains("make_date", suggestion.SuggestedSql);
        Assert.Contains("$1", suggestion.SuggestedSql);
        Assert.Contains("ORDER BY o.id", suggestion.SuggestedSql);
        Assert.Contains("LIMIT $2", suggestion.SuggestedSql);
        Assert.Empty(rule.Suggest(suggestion.SuggestedSql));
    }

    [Theory]
    [InlineData("BETWEEN 1 AND 9998", "BETWEEN 2000 AND 2100")]
    [InlineData("BETWEEN", "NOT BETWEEN")]
    [InlineData("o.ordered_at >=", "o.ordered_at >")]
    [InlineData("+ 1", "+ 2")]
    [InlineData("ELSE extract(year FROM o.ordered_at)", "ELSE extract(year FROM o.other_at)")]
    [InlineData("ELSE extract(year FROM o.ordered_at) =", "ELSE extract(year FROM o.ordered_at) <>")]
    [InlineData("least($1::pg_catalog.int4", "least($2::pg_catalog.int4")]
    [InlineData("ELSE", "WHEN true THEN true ELSE")]
    public void SimilarButDifferentYearCaseIsNotTreatedAsOurLegacyRewrite(string before, string after)
    {
        string predicate = LegacyComparison("o.ordered_at", "$1::pg_catalog.int4", "=");
        string modified = predicate.Replace(before, after, StringComparison.Ordinal);
        Assert.NotEqual(predicate, modified);

        Assert.Empty(new YearRangeRewriteRule().Suggest("SELECT o.id FROM lab.orders o WHERE " + modified));
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("plpgsql")]
    public void StoredYearlyRoutineCanBeCollectedAgainAndKeepsItsSurroundingLogic(string language)
    {
        string query = "SELECT o.id FROM lab.orders o WHERE " + LegacyComparison("o.ordered_at", "p_year::pg_catalog.int4", "=") +
            " AND o.status = 'paid' ORDER BY o.id DESC LIMIT p_limit";
        string body = language == "sql" ? query : "BEGIN\n-- Az évellenőrzés és a visszatérés megmarad.\n" +
            "IF p_year < 2000 OR p_year > 2100 THEN RAISE EXCEPTION 'Invalid year'; END IF;\nRETURN QUERY " + query + ";\nEND;";
        var source = new RoutineSource(new(1, "lab", "yearly_orders", "f", "p_year integer, p_limit integer"),
            $"CREATE OR REPLACE FUNCTION lab.yearly_orders(p_year integer, p_limit integer DEFAULT 200) RETURNS SETOF integer LANGUAGE {language} STABLE AS $body${body}$body$");
        var planner = new RoutineOptimizationPlanner();

        var plan = planner.Prepare(source);

        var change = Assert.Single(plan.Changes);
        Assert.Contains("p_year", change.SuggestedSql);
        Assert.Contains("p_limit", change.SuggestedSql);
        Assert.Contains("ORDER BY o.id DESC LIMIT p_limit", change.SuggestedSql);
        Assert.Contains("o.status = 'paid'", change.SuggestedSql);
        Assert.DoesNotContain("CASE", plan.ReplacementDefinition);
        Assert.DoesNotContain("$100000", plan.ReplacementDefinition);
        Assert.Equal(new DatabaseColumnReference("lab", "orders", "ordered_at"), change.Suggestion.MetadataRequirement!.Column);
        if (language == "plpgsql")
        {
            Assert.Contains("-- Az évellenőrzés és a visszatérés megmarad.", plan.ReplacementDefinition);
            Assert.Contains("IF p_year < 2000 OR p_year > 2100 THEN RAISE EXCEPTION 'Invalid year'; END IF;", plan.ReplacementDefinition);
            Assert.Contains("RETURN QUERY", plan.ReplacementDefinition);
        }
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
        Assert.Empty(planner.Prepare(source with { Definition = plan.ReplacementDefinition }).Changes);
    }

    [Fact]
    public void RepeatedBuiltinIntegerCastsAreRecognizedButUnrelatedCaseRemains()
    {
        string predicate = LegacyComparison("o.ordered_at", "$1::integer::pg_catalog.int4", "=");
        var suggestion = Assert.Single(new YearRangeRewriteRule().Suggest(
            "SELECT CASE WHEN o.status = 'paid' THEN o.id ELSE 0 END AS label FROM lab.orders o WHERE " + predicate));

        Assert.Contains("CASE WHEN o.status = 'paid' THEN o.id ELSE 0 END AS label", suggestion.SuggestedSql);
        Assert.DoesNotContain("GREATEST", suggestion.SuggestedSql);
        Assert.DoesNotContain("LEAST", suggestion.SuggestedSql);
    }

    [PostgreSqlMetadataFact]
    public async Task DatabaseFormattedLegacyYearDefinitionIsRecognizedWithoutCallingTheRoutine()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        string schema = "legacy_year_" + Guid.NewGuid().ToString("N");
        string body = "SELECT o.id FROM " + schema + ".orders o WHERE " + LegacyComparison("o.ordered_at", "p_year::pg_catalog.int4", "=");
        await using (var setup = new NpgsqlCommand($"CREATE SCHEMA {schema}; CREATE TABLE {schema}.orders(id integer, ordered_at timestamp); CREATE FUNCTION {schema}.yearly_orders(p_year integer) RETURNS SETOF integer LANGUAGE sql STABLE AS $body${body}$body$", connection))
            await setup.ExecuteNonQueryAsync();
        await using var command = new NpgsqlCommand($"SELECT pg_get_functiondef('{schema}.yearly_orders(integer)'::regprocedure)", connection);
        string stored = (string)(await command.ExecuteScalarAsync())!;

        var plan = new RoutineOptimizationPlanner().Prepare(new(new(1, schema, "yearly_orders", "f", "p_year integer"), stored));

        var change = Assert.Single(plan.Changes);
        Assert.Equal(new DatabaseColumnReference(schema, "orders", "ordered_at"), change.Suggestion.MetadataRequirement!.Column);
        Assert.DoesNotContain("CASE", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    // A korábbi generátor pontos kimenetét vizsgáljuk, nem tetszőleges CASE-kifejezések átírását.
    private static string LegacyComparison(string column, string parameter, string op)
    {
        string year = $"greatest(1, least({parameter}, 9998))";
        string lower = $"pg_catalog.make_date({year}, 1, 1)", upper = $"pg_catalog.make_date({year} + 1, 1, 1)";
        string range = op switch
        {
            "=" => $"{column} >= {lower} AND {column} < {upper}",
            "<>" => $"{column} < {lower} OR {column} >= {upper}",
            ">=" => $"{column} >= {lower}",
            ">" => $"{column} >= {upper}",
            "<" => $"{column} < {lower}",
            _ => $"{column} < {upper}"
        };
        return $"CASE WHEN {parameter} BETWEEN 1 AND 9998 THEN ({range}) ELSE extract(year FROM {column}) {op} {parameter} END";
    }
}
