using Npgsql;
using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class BroaderRewriteLiveTests
{
    [PostgreSqlMetadataFact]
    public async Task ExpandedRules_PreserveRowsNamesAndOrderedPaginationOnRealPostgres()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        string schema = "wide_" + Guid.NewGuid().ToString("N");
        async Task Exec(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, connection);
            await cmd.ExecuteNonQueryAsync();
        }
        async Task Equal(string original, string rewrite, bool ordered = false)
        {
            rewrite = rewrite.TrimEnd().TrimEnd(';');
            await using var compare = new NpgsqlCommand($"SELECT count(*) FROM ((({original}) EXCEPT ALL ({rewrite})) UNION ALL (({rewrite}) EXCEPT ALL ({original}))) d", connection);
            Assert.True((long)(await compare.ExecuteScalarAsync())! == 0, $"Different rows:\n{original}\n{rewrite}");
            async Task<(string[] Names, string[] Rows)> Read(string sql)
            {
                await using var cmd = new NpgsqlCommand(sql, connection);
                await using var reader = await cmd.ExecuteReaderAsync();
                var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
                var rows = new List<string>();
                while (await reader.ReadAsync())
                    rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "<NULL>" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
                return (names, rows.ToArray());
            }
            var a = await Read(original);
            var b = await Read(rewrite);
            Assert.Equal(a.Names, b.Names);
            if (ordered)
                Assert.Equal(a.Rows, b.Rows);
        }
        try
        {
            await Exec($"""
                CREATE SCHEMA {schema};
                CREATE TABLE {schema}.customers(id bigint PRIMARY KEY, customer_id bigint NOT NULL, name text);
                CREATE TABLE {schema}.orders(id bigint PRIMARY KEY, customer_id bigint NOT NULL, name text);
                CREATE TABLE {schema}.t(x int, name text, flag bool, ts timestamp);
                INSERT INTO {schema}.customers VALUES (1,1,'A'),(2,1,'A'),(3,2,NULL),(4,2,NULL),(5,3,'b'),(6,4,'a');
                INSERT INTO {schema}.orders VALUES (1,1,'one'),(2,1,'two'),(3,2,NULL),(4,5,'four');
                INSERT INTO {schema}.t VALUES
                  (1,'A',true,'2024-01-01'),(1,'A',true,'2024-01-01'),(2,NULL,false,'2024-01-01 12:00:00'),
                  (3,'b',NULL,'2024-01-01 12:59:59'),(4,'a',false,'2024-04-01'),(5,'X',true,'2024-07-01'),
                  (NULL,NULL,NULL,NULL),(6,'inf',true,'infinity'),(7,'negative',false,'-infinity');
                """);
            var options = new DatabaseConnectionOptions { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
            var references = new[] { "customers", "orders", "t" }.Select(n => new DatabaseTableReference(schema, n)).ToArray();
            var snapshot = await new PostgreSqlIndexMetadataService().LoadSnapshotAsync(options, builder.Password ?? "", references);
            var tables = new List<DatabaseTableMetadata>();
            foreach (var reference in references)
                tables.Add((await snapshot.GetTableAsync(options, "", reference))!);
            Assert.All(tables, t => Assert.Equal(t.Columns.Count, t.TotalColumnCount));
            var engine = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(tables));
            var distinct = new DistinctRowNumberRewriteRule(tables);
            string[] queries =
            [
                $"SELECT DISTINCT c.name,o.customer_id FROM {schema}.customers c LEFT JOIN {schema}.orders o ON o.customer_id=c.id",
                $"SELECT DISTINCT name AS \"__spv_col_1\",customer_id AS x FROM {schema}.customers ORDER BY x,1 NULLS LAST",
                $"SELECT DISTINCT lower(name) AS n FROM {schema}.customers ORDER BY n DESC NULLS LAST LIMIT 3 OFFSET 1",
                $"SELECT DISTINCT lower(name) FROM {schema}.customers ORDER BY lower(name)",
                $"SELECT DISTINCT name,customer_id FROM {schema}.customers ORDER BY 2,1 NULLS LAST FETCH FIRST 3 ROWS WITH TIES",
                $"SELECT DISTINCT name AS n,count(*) AS cnt FROM {schema}.customers GROUP BY n HAVING count(*)>1 ORDER BY n NULLS LAST",
                $"WITH q AS (SELECT name FROM {schema}.customers) SELECT DISTINCT name FROM q ORDER BY name NULLS LAST",
                $"SELECT DISTINCT q.name FROM (SELECT name FROM {schema}.customers UNION ALL SELECT name FROM {schema}.orders) q ORDER BY q.name NULLS LAST",
                $"SELECT DISTINCT c.name,(SELECT count(*) FROM {schema}.orders o WHERE o.customer_id=c.id) AS cnt FROM {schema}.customers c ORDER BY 1 NULLS LAST,2",
                $"SELECT DISTINCT name,row_number() OVER (ORDER BY id) AS r FROM {schema}.customers ORDER BY r",
                $"SELECT DISTINCT name AS rn,customer_id AS rn FROM {schema}.customers ORDER BY 1 NULLS LAST,2",
                $"SELECT DISTINCT name AS \"A B\",customer_id AS \"__spv_rn\" FROM {schema}.customers ORDER BY 1 NULLS LAST,2",
                $"SELECT DISTINCT nullif(name,'A') FROM {schema}.customers ORDER BY 1 NULLS LAST",
                $"SELECT DISTINCT c.* FROM {schema}.customers c ORDER BY c.id",
                $"SELECT DISTINCT * FROM {schema}.customers c JOIN {schema}.orders o ON c.id=o.customer_id ORDER BY 1,4",
                $"SELECT DISTINCT 1 AS value",
                $"SELECT DISTINCT c.name FROM {schema}.customers c WHERE false"
            ];
            foreach (var sql in queries)
            {
                var suggestion = Assert.Single(distinct.Suggest(sql));
                Assert.True(suggestion.IsAlternative);
                Assert.Equal(sql.Contains("DISTINCT *") || sql.Contains("DISTINCT c.*"), suggestion.RequiresRelationalMetadata);
                Assert.Equal(sql, suggestion.OriginalSql);
                Assert.Contains("AS MATERIALIZED", suggestion.SuggestedSql);
                Assert.Null(Parser.Parse(suggestion.SuggestedSql).Error);
                Assert.Empty(distinct.Suggest(suggestion.SuggestedSql));
                await Equal(sql, suggestion.SuggestedSql, ordered: sql.Contains("ORDER BY"));
            }

            var cases = new List<(string Sql, string Rule)>
            {
                ($"WITH q AS (SELECT * FROM {schema}.t WHERE x+1=5 OR NOT(x+1=2)) SELECT * FROM q", "ARITHMETIC_EQUALITY_REWRITE"),
                ($"SELECT * FROM {schema}.t WHERE NOT(name LIKE 'A') OR x IN (2)", "LIKE_LITERAL_REWRITE"),
                ($"SELECT * FROM {schema}.t WHERE NOT(x IN(NULL))", "SINGLETON_IN_REWRITE"),
                ($"SELECT * FROM {schema}.t WHERE 1=x OR x=2", "OR_TO_IN_REWRITE"),
                ($"SELECT * FROM {schema}.t WHERE x IN(1,1,2)", "DUPLICATE_IN_REWRITE"),
                ($"SELECT * FROM {schema}.t WHERE x+1=5 UNION ALL SELECT * FROM {schema}.t WHERE x IN(2)", "ARITHMETIC_EQUALITY_REWRITE"),
                ($"SELECT c.id FROM {schema}.customers c WHERE (SELECT count(*) FROM {schema}.orders o JOIN {schema}.customers d ON d.id=o.customer_id WHERE d.id=c.id)>0", "COUNT_EXISTENCE_REWRITE"),
                ($"SELECT c.id,count(*) AS n FROM {schema}.customers c JOIN {schema}.orders o ON c.id=o.customer_id GROUP BY c.id HAVING c.id>1 AND count(*)>0", "HAVING_GROUP_KEY_REWRITE"),
                ($"SELECT c.name,count(*) AS n FROM {schema}.customers c GROUP BY c.name HAVING c.name='A'", "HAVING_GROUP_KEY_REWRITE"),
                ($"SELECT c.id FROM {schema}.customers c WHERE c.id NOT IN(SELECT o.customer_id FROM {schema}.orders o WHERE o.id>1) OR c.id=1 ORDER BY c.id LIMIT 2", "NOT_IN_EXISTS_REWRITE"),
                ($"SELECT id FROM {schema}.customers WHERE id NOT IN(SELECT customer_id FROM {schema}.orders) ORDER BY id", "NOT_IN_EXISTS_REWRITE"),
                ($"SELECT c.id FROM {schema}.customers c LEFT JOIN {schema}.orders o ON c.id=o.customer_id WHERE o.id IS NULL AND c.id>1", "LEFT_JOIN_ANTI_REWRITE"),
                ($"SELECT DISTINCT c.id FROM {schema}.customers c JOIN {schema}.orders o ON c.id=o.customer_id WHERE c.id>1", "DISTINCT_JOIN_EXISTS_REWRITE"),
                ($"WITH q AS (SELECT 1) SELECT DISTINCT id FROM {schema}.customers", "REDUNDANT_DISTINCT_REWRITE"),
            };
            foreach (int yes in new[] { 0, 1 })
                foreach (int expected in new[] { 0, 1 })
                    cases.Add(($"SELECT * FROM {schema}.t WHERE NOT(CASE WHEN flag THEN {yes} ELSE {1 - yes} END={expected})", "BOOLEAN_CASE_REWRITE"));
            foreach (string op in new[] { "=", "<>", "<", "<=", ">", ">=" })
            {
                cases.Add(($"SELECT * FROM {schema}.t WHERE ts::date {op} DATE '2024-01-01'", "DATE_CAST_RANGE_REWRITE"));
                cases.Add(($"SELECT * FROM {schema}.t WHERE extract(year FROM ts) {op} 2024", "YEAR_RANGE_REWRITE"));
                foreach (var (part, boundary) in new[] { ("year", "2024-01-01"), ("quarter", "2024-04-01"), ("month", "2024-01-01"), ("week", "2024-01-01"), ("day", "2024-01-01"), ("hour", "2024-01-01 12:00:00"), ("minute", "2024-01-01 12:00:00"), ("second", "2024-01-01 12:00:00") })
                    cases.Add(($"SELECT * FROM {schema}.t WHERE NOT(date_trunc('{part}',ts) {op} TIMESTAMP '{boundary}')", "DATE_TRUNC_RANGE_REWRITE"));
            }
            foreach (var (sql, rule) in cases)
            {
                var individual = engine.Suggest(sql).First(s => s.RuleId == rule);
                Assert.Equal(sql, individual.OriginalSql);
                Assert.Null(Parser.Parse(individual.SuggestedSql).Error);
                var rewrite = engine.SuggestCombined(sql);
                Assert.True(rewrite is not null, "Missing rewrite: " + sql);
                Assert.Null(Parser.Parse(rewrite!.SuggestedSql).Error);
                await Equal(sql, rewrite!.SuggestedSql, ordered: sql.Contains("ORDER BY"));
            }
        }
        finally { await Exec($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
    }
}
