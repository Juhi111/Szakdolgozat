using Npgsql;
using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineCatalogRewriteDemoTests
{
    private static readonly (string Name, string[] Values, string[] Rules)[] Examples =
    [
        ("spv_demo_yearly_summary", [], ["ARITHMETIC_EQUALITY_REWRITE", "YEAR_RANGE_REWRITE", "HAVING_GROUP_KEY_REWRITE", "DUPLICATE_IN_REWRITE", "DUPLICATE_IN_REWRITE"]),
        ("spv_demo_daily_orders", ["'2024-06-15'"], ["ARITHMETIC_EQUALITY_REWRITE", "LIKE_LITERAL_REWRITE", "DATE_CAST_RANGE_REWRITE"]),
        ("spv_demo_monthly_orders", [], ["ARITHMETIC_EQUALITY_REWRITE", "DATE_TRUNC_RANGE_REWRITE", "OR_TO_IN_REWRITE"]),
        ("spv_demo_customer_orders", ["42"], ["ARITHMETIC_EQUALITY_REWRITE", "SINGLETON_IN_REWRITE"])
    ];
    private static string Script() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "szakdoga-lab-routines.sql"));

    [Theory]
    [InlineData("spv_demo_yearly_summary")]
    [InlineData("spv_demo_daily_orders")]
    [InlineData("spv_demo_monthly_orders")]
    [InlineData("spv_demo_customer_orders")]
    public void DemoFunctionProducesTheAdvertisedRewritesAfterParameterPreparation(string name)
    {
        var parsed = Parser.Parse(Script());
        Assert.Null(parsed.Error);
        var raw = Assert.Single(parsed.Value!.Stmts.Where(s => s.Stmt.CreateFunctionStmt?.Funcname.Last().String.Sval == name));
        var definition = new ParseResult { Version = parsed.Value.Version };
        definition.Stmts.Add(raw.Clone());
        var deparsed = Parser.Deparse(definition);
        Assert.Null(deparsed.Error);
        PrepareAndSuggest(name, deparsed.Value!);
    }

    private static SqlRewriteSuggestion PrepareAndSuggest(string name, string definition)
    {
        var example = Examples.Single(e => e.Name == name);
        string sql = RoutineSqlPreparation.Parse(definition).BuildSql(example.Values);
        var engine = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault());
        var suggestion = engine.SuggestCombined(sql);
        Assert.NotNull(suggestion);
        Assert.Equal(example.Rules.Order(), suggestion!.AppliedSteps.Select(s => s.RuleId).Order());
        Assert.Null(Parser.Parse(suggestion.SuggestedSql).Error);
        Assert.Null(engine.SuggestCombined(suggestion.SuggestedSql));
        return suggestion;
    }

    [PostgreSqlMetadataFact]
    public async Task DemoIsRepeatableAndFunctionPreparedBodyAndRewriteReturnTheSameNonemptyResults()
    {
        string connectionString = Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!;
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var options = new DatabaseConnectionOptions
        {
            Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, TlsMode = DatabaseTlsMode.Disable
        };
        string schema = "routine_rewrite_test_" + Guid.NewGuid().ToString("N");
        string script = Script().Replace("szakdoga_lab", schema);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        async Task Execute(string text) { await using var command = new NpgsqlCommand(text, connection); await command.ExecuteNonQueryAsync(); }
        async Task<object?> Scalar(string text) { await using var command = new NpgsqlCommand(text, connection); return await command.ExecuteScalarAsync(); }
        async Task AssertSameRows(string left, string right)
        {
            left = left.TrimEnd().TrimEnd(';');
            right = right.TrimEnd().TrimEnd(';');
            Assert.Equal(false, await Scalar($"SELECT EXISTS (({left}) EXCEPT ALL ({right}))"));
            Assert.Equal(false, await Scalar($"SELECT EXISTS (({right}) EXCEPT ALL ({left}))"));
        }
        try
        {
            await Execute(script);
            await Execute(script);
            Assert.Equal(40000L, await Scalar($"SELECT count(*) FROM {schema}.spv_demo_orders"));
            var service = new PostgreSqlRoutineCatalogService();
            var routines = await service.SearchAsync(options, builder.Password ?? "", "spv_demo_", schema);
            Assert.Equal(4, routines.Count);
            foreach (var routine in routines)
            {
                string? definition = await service.GetDefinitionAsync(options, builder.Password ?? "", routine);
                Assert.NotNull(definition);
                var suggestion = PrepareAndSuggest(routine.Name, definition!);
                var example = Examples.Single(e => e.Name == routine.Name);
                string call = $"SELECT * FROM {schema}.{routine.Name}({string.Join(", ", example.Values)})";
                Assert.True((long)(await Scalar($"SELECT count(*) FROM ({call}) AS result"))! > 0);
                await AssertSameRows(call, suggestion.OriginalSql);
                await AssertSameRows(suggestion.OriginalSql, suggestion.SuggestedSql);
                await Execute("EXPLAIN (ANALYZE, FORMAT JSON) " + suggestion.SuggestedSql);
            }
        }
        finally
        {
            await Execute("ROLLBACK");
            await Execute($"DROP SCHEMA IF EXISTS {schema} CASCADE");
        }
    }
}
