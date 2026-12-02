using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.PlanRules;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class EducationalRulesLiveTests
{
    [PostgreSqlMetadataFact]
    public async Task CatalogOperatorClassesAndMaterializedCte_AreReadFromPostgres()
    {
        var b = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        await using var connection = new NpgsqlConnection(b.ConnectionString);
        await connection.OpenAsync();
        string schema = "educational_" + Guid.NewGuid().ToString("N");
        async Task Execute(string sql)
        {
            await using var c = new NpgsqlCommand(sql, connection);
            await c.ExecuteNonQueryAsync();
        }
        try
        {
            await Execute($"""
                CREATE SCHEMA {schema};
                CREATE TABLE {schema}.people(id int PRIMARY KEY, name text, ts timestamp);
                INSERT INTO {schema}.people SELECT i, 'anna-' || i, TIMESTAMP '2024-01-31' + i * INTERVAL '1 second' FROM generate_series(1,12000) i;
                CREATE INDEX names_btree ON {schema}.people(name) INCLUDE(ts);
                ANALYZE {schema}.people;
                """);
            var options = new DatabaseConnectionOptions { Host = b.Host!, Port = b.Port, Database = b.Database!, Username = b.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
            var reader = new PostgreSqlIndexMetadataService();
            var table = await reader.GetTableAsync(options, b.Password ?? "", new(schema, "people"));
            Assert.NotNull(table);
            var index = Assert.Single(table.Indexes.Where(i => i.Name == "names_btree"));
            Assert.Equal("text_ops", index.Elements[0].OperatorClassName);
            Assert.Null(index.Elements[0].OperatorClassExtension);
            Assert.Null(index.Elements[1].OperatorClassName); // INCLUDE is not an indexed search key.

            // Install into this disposable test schema only when absent; leave any pre-existing extension untouched.
            await using var ext = new NpgsqlCommand("SELECT n.nspname FROM pg_extension e JOIN pg_namespace n ON n.oid=e.extnamespace WHERE e.extname='pg_trgm'", connection);
            string? extensionSchema = await ext.ExecuteScalarAsync() as string;
            if (extensionSchema is null)
            {
                await Execute($"CREATE EXTENSION pg_trgm SCHEMA {schema}");
                extensionSchema = schema;
            }
            string quotedExtensionSchema = '"' + extensionSchema.Replace("\"", "\"\"") + '"';
            await Execute($"CREATE INDEX names_trgm ON {schema}.people USING gin(name {quotedExtensionSchema}.gin_trgm_ops)");
            table = await reader.GetTableAsync(options, b.Password ?? "", new(schema, "people"));
            Assert.NotNull(table);
            var trigram = Assert.Single(table.Indexes.Where(i => i.Name == "names_trgm"));
            Assert.Equal("pg_trgm", trigram.Elements[0].OperatorClassExtension);
            Assert.Equal("gin_trgm_ops", trigram.Elements[0].OperatorClassName);
            var observation = Assert.Single(IndexMetadataAnalysisService.Evaluate(table,
                $"SELECT * FROM {schema}.people WHERE name LIKE '%anna%'", new()).Where(o => o.RuleId == "TRIGRAM_SEARCH_CANDIDATE"));
            Assert.Contains("names_trgm", observation.Description);

            await using var explain = new NpgsqlCommand($"EXPLAIN (ANALYZE, VERBOSE, FORMAT JSON) WITH x AS MATERIALIZED (SELECT * FROM {schema}.people) SELECT * FROM x WHERE id=1", connection);
            var plan = new PostgreSqlPlanService().ParsePlans((string)(await explain.ExecuteScalarAsync())!)[0];
            var finding = Assert.Single(new PlanAnalysisService([new HighFilterRemovalRule(10000, .8)]).AnalyzePlans([plan]).Where(f => f.RuleId == "CTE_LATE_FILTER"));
            Assert.Equal(11999, finding.Assessment!.Evidence[0].Value);
            await using var boundary = new NpgsqlCommand($"SELECT count(*) FROM {schema}.people WHERE ts BETWEEN '2024-01-01' AND '2024-01-31'", connection);
            Assert.Equal(0L, await boundary.ExecuteScalarAsync());
            await using var wholeDay = new NpgsqlCommand($"SELECT count(*) FROM {schema}.people WHERE ts >= '2024-01-01' AND ts < '2024-02-01'", connection);
            Assert.Equal(12000L, await wholeDay.ExecuteScalarAsync());
        }
        finally { await Execute($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
    }
}
