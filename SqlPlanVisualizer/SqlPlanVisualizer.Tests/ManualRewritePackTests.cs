using Npgsql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class ManualRewritePackTests
{
    [PostgreSqlMetadataFact]
    public async Task AllSixtyExamplesExecuteAgainstTheirOwnFixture()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "TestData", "Manual");
        var files = Directory.GetFiles(Path.Combine(root, "queries"), "*.sql").OrderBy(p => p).ToArray();
        Assert.Equal(60, files.Length);
        var schema = "manual_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        try
        {
            var setup = (await File.ReadAllTextAsync(Path.Combine(root, "00-setup.sql"))).Replace("spv_playground", schema);
            await using (var command = new NpgsqlCommand(setup, connection)) await command.ExecuteNonQueryAsync();
            foreach (var file in files)
            {
                var sql = (await File.ReadAllTextAsync(file)).Replace("spv_playground", schema);
                await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 30 };
                await using var reader = await command.ExecuteReaderAsync();
                Assert.True(reader.FieldCount > 0, Path.GetFileName(file));
                while (await reader.ReadAsync()) { }
            }
        }
        finally
        {
            await using var cleanup = new NpgsqlCommand($"ROLLBACK; DROP SCHEMA IF EXISTS {schema} CASCADE", connection);
            await cleanup.ExecuteNonQueryAsync();
        }
    }
}
