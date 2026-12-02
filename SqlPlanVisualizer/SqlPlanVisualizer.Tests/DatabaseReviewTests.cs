using Npgsql;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;
namespace SqlPlanVisualizer.Tests;
public class DatabaseReviewTests
{
    [PostgreSqlMetadataFact]
    public async Task GeneralReviewIsSchemaBoundedAndReportsTruncation()
    {
        string connectionString = Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!;
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        string schema = "review_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        try
        {
            await using var setup = new NpgsqlCommand($"CREATE SCHEMA {schema}; CREATE TABLE {schema}.a_parent(id integer PRIMARY KEY); CREATE TABLE {schema}.b_child(parent_id integer REFERENCES {schema}.a_parent(id)); " + string.Join(" ", Enumerable.Range(1, 65).Select(i => $"CREATE TABLE {schema}.t{i:000}(id integer);")), connection);
            await setup.ExecuteNonQueryAsync();
            var options = new DatabaseConnectionOptions { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
            var report = await new PostgreSqlDatabaseReviewService().ReviewAsync(options, builder.Password ?? "", schema);
            Assert.Equal(64, report.Items.Select(i => i.Table).Distinct().Count());
            Assert.All(report.Items, i => Assert.StartsWith(schema + ".", i.Table));
            Assert.Contains(report.Notices, n => n.Contains("Részleges"));
            Assert.Contains(report.Items, i => i.RuleId == "FOREIGN_KEY_INDEX_CANDIDATE");
            await using var verify = new NpgsqlCommand($"SELECT count(*) FROM {schema}.b_child", connection);
            Assert.Equal(0L, await verify.ExecuteScalarAsync());
        }
        finally { await using var cleanup = new NpgsqlCommand($"DROP SCHEMA IF EXISTS {schema} CASCADE", connection); await cleanup.ExecuteNonQueryAsync(); }
    }
}
