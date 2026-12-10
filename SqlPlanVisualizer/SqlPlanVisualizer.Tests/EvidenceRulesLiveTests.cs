using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.CombinedRules;
using SqlPlanVisualizer.Core.Analysis.PlanRules;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;
namespace SqlPlanVisualizer.Tests;

public class EvidenceRulesLiveTests
{
    [PostgreSqlMetadataFact]
    public async Task DateTruncBoundaries_RealSubplanLink_AndFkMetadata()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        string schema = "evidence_" + Guid.NewGuid().ToString("N");
        async Task Execute(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, connection);
            await cmd.ExecuteNonQueryAsync();
        }
        try
        {
            await Execute($"""
                CREATE SCHEMA {schema};
                CREATE TABLE {schema}.customers(id int PRIMARY KEY);
                CREATE TABLE {schema}.events(id int, customer_id int REFERENCES {schema}.customers(id), ts timestamp);
                INSERT INTO {schema}.customers SELECT generate_series(1,200);
                INSERT INTO {schema}.events SELECT i, 1+i%200, TIMESTAMP '2024-01-01'+i*INTERVAL '1 hour' FROM generate_series(1,2000) i;
                INSERT INTO {schema}.events VALUES(2001,1,NULL),(2002,1,'-infinity'),(2003,1,'infinity'),
                    (2004,1,'2024-02-29 00:00:00'),(2005,1,'2024-02-29 23:59:59.999999'),
                    (2006,1,'2024-03-01 00:00:00'),(2006,1,'2024-03-01 00:00:00');
                ANALYZE {schema}.customers; ANALYZE {schema}.events;
                """);
            foreach (var zone in new[] { "UTC", "Europe/Budapest", "America/New_York" })
            {
                await Execute($"SET TIME ZONE '{zone}'");
                foreach (var (part, date) in new[] { ("day", "2024-02-29"), ("month", "2024-02-01"), ("year", "2024-01-01") })
                {
                    string original = $"SELECT * FROM {schema}.events WHERE date_trunc('{part}',ts)=TIMESTAMP '{date}'";
                    string changed = Assert.Single(new DateTruncRangeRewriteRule().Suggest(original)).SuggestedSql;
                    await using var equal = new NpgsqlCommand($"SELECT count(*) FROM ((({original}) EXCEPT ALL ({changed})) UNION ALL (({changed}) EXCEPT ALL ({original}))) d", connection);
                    Assert.Equal(0L, (long)(await equal.ExecuteScalarAsync())!);
                }
            }
            string scalarSql = $"SELECT (SELECT count(*) FROM {schema}.events e WHERE e.customer_id=c.id) FROM {schema}.customers c";
            await using var explain = new NpgsqlCommand("EXPLAIN (ANALYZE, VERBOSE, FORMAT JSON) " + scalarSql, connection);
            string json = (string)(await explain.ExecuteScalarAsync())!;
            var plan = new PostgreSqlPlanService().ParsePlans(json)[0];
            var summary = new PostgreSqlQueryService().ParseSummary(scalarSql).Statements[0];
            // Az alacsony időhatárral a mezők megfeleltetését vizsgáljuk, nem a gép teljesítményét.
            var findings = new PlanAnalysisService([new RepeatedSubplanRule(100, .001)]).AnalyzePlans([plan]);
            var result = new CombinedAnalysisResult(new(summary, plan), new CorrelatedScalarSubqueryRule().Analyze(summary), findings);
            Assert.Single(new CorrelatedScalarWithRepeatedSubplanRule().Analyze(result));

            var options = new DatabaseConnectionOptions { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
            var reader = new PostgreSqlIndexMetadataService();
            var table = (await reader.GetTableAsync(options, builder.Password ?? "", new(schema, "events")))!;
            Assert.Single(ForeignKeyIndexAnalysis.Evaluate(table, plan.Root));
            await Execute($"CREATE INDEX ON {schema}.events(customer_id, ts)");
            table = (await reader.GetTableAsync(options, builder.Password ?? "", new(schema, "events")))!;
            Assert.Empty(ForeignKeyIndexAnalysis.Evaluate(table, plan.Root));
        }
        finally { await Execute($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
    }
}
