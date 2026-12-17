using Npgsql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class DistinctRowNumberRewriteTests
{
    private static DistinctRowNumberRewriteRule Rule() => new();
    private const string Sql = "SELECT DISTINCT c.name, c.customer_id FROM lab.customers c WHERE c.customer_id > 0";

    [Fact]
    public void Alternative_PartitionsByEveryOutputAndPreservesFilterAndNames()
    {
        var suggestion = Assert.Single(Rule().Suggest(Sql));
        Assert.True(suggestion.IsAlternative);
        Assert.False(suggestion.RequiresRelationalMetadata);
        Assert.Contains("Mérhető alternatíva", suggestion.DisplayName);
        Assert.Contains("row_number() OVER (PARTITION BY __spv_col_0, __spv_col_1)", suggestion.SuggestedSql);
        Assert.Contains("c.customer_id > 0", suggestion.SuggestedSql);
        Assert.Contains("AS name", suggestion.SuggestedSql);
        Assert.Contains("AS customer_id", suggestion.SuggestedSql);
        Assert.True(new PostgreSqlQueryService().ParseSummary(suggestion.SuggestedSql).IsSuccess);
        Assert.Empty(Rule().Suggest(suggestion.SuggestedSql));
    }

    [Fact]
    public void Alternative_IsShownSeparatelyAndNeverCombined()
    {
        var engine = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault([RelationalRewriteTests.Table("customers")]));
        Assert.Null(engine.SuggestCombined(Sql));
        var statement = new SqlStatementSummary { StatementIndex = 1, TextStart = 0, TextLength = Sql.Length };
        Assert.True(Assert.Single(engine.SuggestCombinedStatement(Sql, statement)).IsAlternative);
        var both = engine.SuggestCombinedStatement(RelationalRewriteTests.Distinct,
            new SqlStatementSummary { StatementIndex = 1, TextStart = 0, TextLength = RelationalRewriteTests.Distinct.Length });
        Assert.Equal(2, both.Count);
        Assert.False(both[0].IsAlternative);
        Assert.True(both[1].IsAlternative);
    }

    [Theory]
    [InlineData("SELECT DISTINCT c.* FROM lab.customers c")]
    [InlineData("SELECT DISTINCT c.name FROM lab.customers c WHERE random() > 0.5")]
    [InlineData("SELECT DISTINCT c.name FROM lab.customers c UNION SELECT 'x'")]
    [InlineData("SELECT DISTINCT c.name FROM lab.customers c; SELECT 1")]
    [InlineData("SELECT c.name FROM lab.customers c")]
    [InlineData("invalid sql")]
    public void UnsupportedShapes_AreNotRewritten(string sql) => Assert.Empty(Rule().Suggest(sql));

    [Theory]
    [InlineData("SELECT DISTINCT EXTRACT(year FROM created_at) FROM lab.events")]
    [InlineData("SELECT DISTINCT id, EXTRACT(month FROM created_at) FROM lab.events")]
    [InlineData("SELECT DISTINCT EXTRACT(year FROM created_at)::int FROM lab.events")]
    [InlineData("SELECT DISTINCT (SELECT EXTRACT(year FROM created_at)) FROM lab.events")]
    [InlineData("SELECT DISTINCT CASE WHEN true THEN 1 ELSE EXTRACT(year FROM created_at) END FROM lab.events")]
    public void VersionDependentExtractNameNeedsExplicitAlias(string sql) => Assert.Empty(Rule().Suggest(sql));

    [Theory]
    [InlineData("EXTRACT(year FROM created_at) AS year_value", "year_value")]
    [InlineData("EXTRACT(year FROM created_at) AS \"Year value\"", "Year value")]
    [InlineData("date_part('year', created_at)", "date_part")]
    [InlineData("EXTRACT(year FROM created_at) AS extract", "extract")]
    [InlineData("events.extract", "extract")]
    [InlineData("created_at::text", "created_at")]
    [InlineData("'x'::text", "text")]
    [InlineData("CASE WHEN true THEN 1 ELSE 2 END", "case")]
    [InlineData("coalesce(NULL, 1)", "coalesce")]
    [InlineData("(SELECT 1 AS answer)", "answer")]
    public void StableOutputColumnNamesArePreserved(string projection, string name)
    {
        var result = Assert.Single(Rule().Suggest("SELECT DISTINCT " + projection + " FROM lab.events"));
        var output = new PostgreSqlQueryParser().Parse(result.SuggestedSql).Stmts[0].Stmt.SelectStmt;
        Assert.Equal(name, Assert.Single(output.TargetList).ResTarget.Name);
    }

    [Fact]
    public async Task StructuralCheck_DoesNotRequireTableMetadataAndRejectsTamperedSql()
    {
        var metadata = new RelationalRewriteTests.FakeTables();
        var service = new SqlRewriteComparisonService(null!, new SqlAnalysisService([]), new PlanAnalysisService([]), relationalMetadataService: metadata);
        var suggestion = Assert.Single(Rule().Suggest(Sql));
        var check = await service.CheckMetadataAsync(RelationalRewriteTests.Original(Sql), suggestion, RelationalRewriteTests.Options(), "");
        Assert.False(check.BlocksExecution);
        metadata.Items.Add(RelationalRewriteTests.Table("customers"));
        check = await service.CheckMetadataAsync(RelationalRewriteTests.Original(Sql), suggestion, RelationalRewriteTests.Options(), "");
        Assert.False(check.BlocksExecution);
        check = await service.CheckMetadataAsync(RelationalRewriteTests.Original(Sql), suggestion with
        {
            SuggestedSql = "SELECT 1"
        }, RelationalRewriteTests.Options(), "");
        Assert.True(check.BlocksExecution);
    }

    [PostgreSqlMetadataFact]
    public async Task LivePostgres_PreservesDuplicatesNullsAliasesAndEmptyResults()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        // A tesztadatokat tranzakció védi: visszagörgetéskor minden objektum eltűnik, hibás ellenőrzés után is.
        await using var transaction = await connection.BeginTransactionAsync();
        string schema = "rn_" + Guid.NewGuid().ToString("N");
        await using (var setup = new NpgsqlCommand($"CREATE SCHEMA {schema}; CREATE TABLE {schema}.customers(id bigint, customer_id bigint, name text); " +
            $"INSERT INTO {schema}.customers VALUES (1,1,'A'),(2,1,'A'),(3,NULL,NULL),(4,NULL,NULL),(5,2,'A'),(6,1,NULL),(7,1,'a');", connection, transaction))
            await setup.ExecuteNonQueryAsync();
        var table = RelationalRewriteTests.Table("customers", schema: schema);
        var rule = new DistinctRowNumberRewriteRule();
        foreach (var projection in new[] { "c.name, c.customer_id", "c.name AS rn, c.customer_id AS rn", "c.name AS \"A B\", c.name AS \"__spv_rn\"", "c.name AS \"a\"\"b\"",
            "c.customer_id::text, 'x'::text", "CASE WHEN c.name IS NULL THEN 'empty' ELSE c.name END",
            "coalesce(c.name, 'empty'), (SELECT c.customer_id AS answer)" })
            foreach (var filter in new[] { "", " WHERE c.customer_id > 0", " WHERE false" })
            {
                var original = $"SELECT DISTINCT {projection} FROM {schema}.customers c{filter}";
                var rewritten = Assert.Single(rule.Suggest(original)).SuggestedSql.TrimEnd().TrimEnd(';');
                await connection.AssertEquivalentRowsAsync(original, rewritten, transaction);
                async Task<(string Name, string Type)[]> Columns(string sql)
                {
                    await using var cmd = new NpgsqlCommand(sql, connection, transaction);
                    await using var reader = await cmd.ExecuteReaderAsync();
                    return Enumerable.Range(0, reader.FieldCount).Select(i => (reader.GetName(i), reader.GetDataTypeName(i))).ToArray();
                }
                Assert.Equal(await Columns(original), await Columns(rewritten));
            }
        await transaction.RollbackAsync();
    }

    [PostgreSqlMetadataFact]
    public async Task LiveExtractWithAliasPreservesResultNamesTypesAndRows()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        const string original = "SELECT DISTINCT EXTRACT(year FROM created_at) AS event_year FROM (VALUES (TIMESTAMP '2024-01-01'), (TIMESTAMP '2024-06-01'), (NULL::timestamp), (NULL::timestamp), (TIMESTAMP '2025-01-01')) events(created_at) ORDER BY event_year";
        string changed = Assert.Single(Rule().Suggest(original)).SuggestedSql;
        async Task<(string Name, string Type, string[] Rows)> Read(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();
            while (await reader.ReadAsync()) rows.Add(reader.IsDBNull(0) ? "NULL" : reader.GetValue(0).ToString()!);
            return (reader.GetName(0), reader.GetDataTypeName(0), rows.ToArray());
        }
        var before = await Read(original);
        var after = await Read(changed);
        Assert.Equal(before.Name, after.Name);
        Assert.Equal(before.Type, after.Type);
        Assert.Equal(before.Rows, after.Rows);
    }
}
