using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public partial class RelationalTableResolutionTests
{
    [PostgreSqlMetadataFact]
    public async Task LiveCatalog_ResolvesSelectedSchemaAndChecksEquivalentResults()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        string schema = "resolve_" + Guid.NewGuid().ToString("N"), other = "other_" + Guid.NewGuid().ToString("N");
        var options = new DatabaseConnectionOptions { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        try
        {
            await connection.ExecuteTestSqlAsync($"""
                CREATE SCHEMA {schema}; CREATE SCHEMA {other};
                CREATE TABLE {schema}.customers(id bigint PRIMARY KEY, name text);
                CREATE TABLE {schema}.orders(id bigint PRIMARY KEY, customer_id bigint NOT NULL);
                CREATE TABLE {other}.customers(id bigint PRIMARY KEY, name text);
                CREATE TABLE {other}.orders(id bigint PRIMARY KEY, customer_id bigint NOT NULL);
                INSERT INTO {schema}.customers VALUES(1,'first'),(2,'second'),(3,NULL);
                INSERT INTO {schema}.orders VALUES(1,1),(2,1);
                INSERT INTO {other}.customers VALUES(4,'unrelated');
                INSERT INTO {other}.orders VALUES(3,2);
                SET search_path = pg_catalog, {schema}, pg_temp;
                """);
            DatabaseTableReference[] references = [new(null, "customers"), new(null, "orders"), new(schema, "customers"), new(other, "customers"), new(other, "orders")];
            var reader = await new PostgreSqlIndexMetadataService().LoadSnapshotAsync(options, builder.Password ?? "", references);
            var tables = new List<DatabaseTableMetadata>();
            foreach (var reference in references)
                tables.Add((await reader.GetTableAsync(options, "", reference))!);
            Assert.Equal(schema, tables[0].Schema);
            Assert.Same(tables[0], tables[2]);
            string[] cases = [RelationalRewriteTests.NotIn.Replace("lab.", ""),
                RelationalRewriteTests.Anti.Replace("lab.", ""),
                RelationalRewriteTests.Distinct.Replace("lab.", ""),
                RelationalRewriteTests.Join.Replace("lab.", ""),
                $"SELECT DISTINCT c.id FROM customers c JOIN {other}.orders o ON o.customer_id=c.id",
                "WITH customers AS (SELECT DISTINCT c.id FROM customers c) SELECT * FROM customers",
                "WITH first AS (SELECT DISTINCT c.id FROM customers c), customers AS (SELECT id FROM first) SELECT * FROM customers",
                "SELECT DISTINCT c.id FROM customers c WHERE EXISTS (WITH customers AS (SELECT 1) SELECT * FROM customers)"];
            foreach (string sql in cases)
            {
                var suggestion = Assert.Single(RelationalRewriteTests.Suggest(sql, tables.ToArray()));
                Assert.Contains(schema + ".customers", suggestion.SuggestedSql);
                string rewritten = suggestion.SuggestedSql.TrimEnd().TrimEnd(';');
                await connection.AssertEquivalentRowsAsync(sql, rewritten);
                var service = new SqlRewriteComparisonService(new UnusedExplain(), new SqlAnalysisService([]), new PlanAnalysisService([]),
                    relationalMetadataService: new PostgreSqlIndexMetadataService());
                Assert.Equal(MetadataCheckStatus.Passed, (await service.CheckSuggestionMetadataAsync(suggestion, options, builder.Password ?? "")).Status);
                options.Schema = other;
                Assert.Equal(MetadataCheckStatus.Failed, (await service.CheckSuggestionMetadataAsync(suggestion, options, builder.Password ?? "")).Status);
                options.Schema = schema;
            }
            var cte = $"WITH customers AS (SELECT id FROM {other}.orders) SELECT DISTINCT id FROM customers";
            Assert.Empty(RelationalRewriteTests.Suggest(cte, tables.ToArray()));
        }
        finally { await connection.ExecuteTestSqlAsync($"DROP SCHEMA IF EXISTS {schema} CASCADE; DROP SCHEMA IF EXISTS {other} CASCADE;"); }
    }
}
