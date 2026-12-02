using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class ManualRewritePackTests
{
    [Fact]
    public void ComplexQueriesOfferMultipleCombinedSteps()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "TestData", "Manual", "complex");
        var engine = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault());
        foreach (var file in Directory.GetFiles(root, "*.sql").Where(p => Path.GetFileName(p) != "all.sql"))
        {
            var suggestion = engine.SuggestCombined(File.ReadAllText(file));
            Assert.True(suggestion is not null && suggestion.AppliedSteps.Count >= 2, Path.GetFileName(file));
        }
    }

    [PostgreSqlMetadataFact]
    public async Task AllExamplesExecuteAgainstTheirOwnFixture()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "TestData", "Manual");
        var files = Directory.GetFiles(Path.Combine(root, "queries"), "*.sql").OrderBy(p => p).ToArray();
        Assert.Equal(60, files.Length);
        var complex = Directory.GetFiles(Path.Combine(root, "complex"), "*.sql").Where(p => Path.GetFileName(p) != "all.sql").ToArray();
        Assert.Equal(8, complex.Length);
        files = files.Concat(complex).ToArray();
        var schema = "manual_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        try
        {
            var setup = (await File.ReadAllTextAsync(Path.Combine(root, "00-setup.sql"))).Replace("spv_playground", schema);
            await using (var command = new NpgsqlCommand(setup, connection))
                await command.ExecuteNonQueryAsync();
            foreach (var file in files)
            {
                var sql = (await File.ReadAllTextAsync(file)).Replace("spv_playground", schema);
                await using (var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 30 })
                {
                    await using var reader = await command.ExecuteReaderAsync();
                    Assert.True(reader.FieldCount > 0, Path.GetFileName(file));
                    while (await reader.ReadAsync())
                    {
                    }
                }
                if (complex.Contains(file))
                {
                    var original = sql.Trim().TrimEnd(';');
                    var suggested = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(sql)!.SuggestedSql.Trim().TrimEnd(';');
                    await using var compare = new NpgsqlCommand($"SELECT count(*) FROM ((({original}) EXCEPT ALL ({suggested})) UNION ALL (({suggested}) EXCEPT ALL ({original}))) differences", connection);
                    Assert.Equal(0L, (long)(await compare.ExecuteScalarAsync())!);
                }
            }
        }
        finally
        {
            await using var cleanup = new NpgsqlCommand($"ROLLBACK; DROP SCHEMA IF EXISTS {schema} CASCADE", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}
