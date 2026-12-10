using Npgsql;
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
    [InlineData("SELECT DISTINCT ON (c.name) c.name FROM lab.customers c")]
    [InlineData("SELECT DISTINCT c.* FROM lab.customers c")]
    [InlineData("SELECT DISTINCT c.name FROM lab.customers c WHERE random() > 0.5")]
    [InlineData("SELECT DISTINCT c.name FROM lab.customers c UNION SELECT 'x'")]
    [InlineData("SELECT DISTINCT c.name FROM lab.customers c; SELECT 1")]
    [InlineData("SELECT c.name FROM lab.customers c")]
    [InlineData("invalid sql")]
    public void UnsupportedShapes_AreNotRewritten(string sql) => Assert.Empty(Rule().Suggest(sql));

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
        foreach (var projection in new[] { "c.name, c.customer_id", "c.name AS rn, c.customer_id AS rn", "c.name AS \"A B\", c.name AS \"__spv_rn\"", "c.name AS \"a\"\"b\"" })
            foreach (var filter in new[] { "", " WHERE c.customer_id > 0", " WHERE false" })
            {
                var original = $"SELECT DISTINCT {projection} FROM {schema}.customers c{filter}";
                var rewritten = Assert.Single(rule.Suggest(original)).SuggestedSql.TrimEnd().TrimEnd(';');
                await using var compare = new NpgsqlCommand($"SELECT count(*) FROM ((({original}) EXCEPT ALL ({rewritten})) UNION ALL (({rewritten}) EXCEPT ALL ({original}))) d", connection, transaction);
                Assert.Equal(0L, (long)(await compare.ExecuteScalarAsync())!);
                async Task<string[]> Names(string sql)
                {
                    await using var cmd = new NpgsqlCommand(sql, connection, transaction);
                    await using var reader = await cmd.ExecuteReaderAsync();
                    return Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
                }
                Assert.Equal(await Names(original), await Names(rewritten));
            }
        await transaction.RollbackAsync();
    }
}
