using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class AggregationAndStructureRewriteLiveTests
{
    [PostgreSqlMetadataFact]
    public async Task NewRulesPreserveValuesMultiplicityColumnNamesAndTypes()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        string schema = "aggregate_" + Guid.NewGuid().ToString("N");
        var options = new DatabaseConnectionOptions { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
        await using var db = new NpgsqlConnection(builder.ConnectionString);
        await db.OpenAsync();
        try
        {
            await db.ExecuteTestSqlAsync($"""
                CREATE SCHEMA {schema};
                CREATE TYPE {schema}.pair_value AS (a integer, b integer);
                CREATE TABLE {schema}.payloads(id bigint, value {schema}.pair_value);
                INSERT INTO {schema}.payloads VALUES (1,ROW(NULL,NULL)),(2,ROW(1,NULL)),(2,ROW(1,NULL)),(3,NULL);
                CREATE TABLE {schema}.customers(id bigint PRIMARY KEY, customer_id bigint NOT NULL, name text);
                CREATE TABLE {schema}.orders(id bigint PRIMARY KEY, customer_id bigint, amount numeric);
                CREATE TABLE {schema}.pairs(id bigint, customer_id bigint, name text, PRIMARY KEY(id,customer_id));
                CREATE TABLE {schema}.nonnull_orders(id bigint PRIMARY KEY, customer_id bigint NOT NULL);
                INSERT INTO {schema}.customers VALUES (1,10,'same'),(2,20,'same'),(3,30,NULL),(4,40,'none');
                INSERT INTO {schema}.orders VALUES (1,1,1.25),(2,1,NULL),(3,3,2.50),(4,NULL,5),(5,99,-2),(6,3,2.50);
                INSERT INTO {schema}.pairs VALUES(1,10,'a'),(1,20,'b'),(2,10,NULL);
                INSERT INTO {schema}.nonnull_orders VALUES(1,10),(2,10),(3,20);
                """);
            var references = new[] { "customers", "orders", "pairs", "nonnull_orders" }.Select(n => new DatabaseTableReference(schema, n)).ToArray();
            var snapshot = await new PostgreSqlIndexMetadataService().LoadSnapshotAsync(options, builder.Password ?? "", references);
            var tables = new List<DatabaseTableMetadata>();
            foreach (var reference in references) tables.Add((await snapshot.GetTableAsync(options, "", reference))!);
            var engine = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(tables));
            (string Id, string Sql)[] cases =
            [
                (AndToNotInRewriteRule.Id, "SELECT id,customer_id FROM lab.orders WHERE customer_id<>1 AND customer_id<>99"),
                (AndToNotInRewriteRule.Id, "SELECT id FROM lab.orders WHERE NOT(customer_id<>1 AND customer_id<>99)"),
                (AndToNotInRewriteRule.Id, "SELECT id FROM lab.orders WHERE customer_id<>1 AND customer_id<>99 AND id>1"),
                (MergeInRewriteRule.Id, "SELECT id FROM lab.orders WHERE customer_id IN (1,3) OR customer_id IN (3,99)"),
                (MergeInRewriteRule.Id, "SELECT id FROM lab.orders WHERE id>1 AND (customer_id IN (1,3) OR customer_id IN (3,99))"),
                (MergeInRewriteRule.Id, "SELECT id FROM lab.orders WHERE customer_id IN (1,3) OR id=4 OR customer_id IN (3,99)"),
                (CountConstantRewriteRule.Id, "SELECT count(1), count(0) FILTER(WHERE amount>0) FROM lab.orders"),
                (CountConstantRewriteRule.Id, "SELECT customer_id,count(1) FROM lab.orders GROUP BY customer_id"),
                (CountConstantRewriteRule.Id, "SELECT id,count(1) OVER(ORDER BY id ROWS BETWEEN 1 PRECEDING AND CURRENT ROW) FROM lab.orders"),
                (DuplicateOrderByRewriteRule.Id, "SELECT id,customer_id FROM lab.orders ORDER BY customer_id DESC NULLS LAST, customer_id ASC NULLS FIRST, id"),
                ("COUNT_EXISTENCE_REWRITE", "SELECT c.id FROM lab.customers c WHERE (SELECT count(o.amount) FROM lab.orders o WHERE o.customer_id=c.id)>0"),
                ("COUNT_EXISTENCE_REWRITE", "SELECT c.id FROM lab.customers c WHERE (SELECT count(o.amount) FROM lab.orders o WHERE o.customer_id=c.id)=0"),
                ("COUNT_EXISTENCE_REWRITE", "SELECT c.id FROM lab.customers c WHERE (SELECT count(p.value) FROM lab.payloads p WHERE p.id=c.id)>0"),
                ("COUNT_EXISTENCE_REWRITE", "SELECT c.id FROM lab.customers c WHERE (SELECT count(p.value) FROM lab.payloads p WHERE p.id=c.id)=0"),
                (CoalesceFilterRewriteRule.Id, "SELECT id,amount FROM lab.orders WHERE COALESCE(amount,0)>1"),
                (CoalesceFilterRewriteRule.Id, "SELECT id,customer_id FROM lab.orders WHERE 0<>COALESCE(customer_id,0)"),
                (CoalesceFilterRewriteRule.Id, "SELECT id FROM lab.orders WHERE COALESCE(customer_id,0)<-1"),
                (MergeInRewriteRule.Id, "SELECT id,customer_id FROM lab.orders WHERE customer_id IN (1,3,99) AND customer_id IN (1,3)"),
                (MergeInRewriteRule.Id, "SELECT id FROM lab.orders WHERE customer_id IN (1,2) AND customer_id IN (3,4)"),
                (MergeInRewriteRule.Id, "SELECT id FROM lab.orders WHERE customer_id IN (1,2,2) AND customer_id IN (1,3) AND customer_id IN (1,4)"),
                (GroupedDistinctRewriteRule.Id, "SELECT DISTINCT customer_id,amount,count(*) FROM lab.orders GROUP BY customer_id,amount"),
                (ExistsSimplificationRewriteRule.Id, "SELECT c.id FROM lab.customers c WHERE EXISTS (SELECT DISTINCT o.customer_id FROM lab.orders o WHERE o.customer_id=c.id ORDER BY o.customer_id LIMIT 2)"),
                (ExistsSimplificationRewriteRule.Id, "SELECT c.id FROM lab.customers c WHERE NOT EXISTS (SELECT * FROM lab.orders o WHERE o.customer_id=c.id LIMIT 2)"),
                (ExistsSimplificationRewriteRule.Id, "SELECT EXISTS (SELECT id FROM lab.orders ORDER BY id FETCH FIRST 2 ROWS WITH TIES)"),
                (LeftJoinInnerRewriteRule.Id, "SELECT c.id,c.name,o.id AS order_id,o.amount FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id WHERE o.amount>0"),
                (LeftJoinInnerRewriteRule.Id, "SELECT c.id,o.id AS order_id FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id WHERE 0<o.id AND c.id>0"),
                (AggregateFilterRewriteRule.Id, "SELECT count(CASE WHEN o.id>1 THEN o.customer_id END), sum(CASE WHEN o.customer_id=1 THEN o.amount END), avg(CASE WHEN o.id<0 THEN o.amount END), min(CASE WHEN o.id>1 THEN o.amount END), count(DISTINCT CASE WHEN o.id>1 THEN o.customer_id END) FROM lab.orders o"),
                (AggregateFilterRewriteRule.Id, "SELECT o.customer_id, sum(CASE WHEN o.id<0 THEN o.amount END) AS total FROM lab.orders o GROUP BY o.customer_id"),
                (RedundantGroupByRewriteRule.Id, "SELECT c.id,c.name,count(*) FROM lab.customers c GROUP BY c.id,c.name"),
                (RedundantGroupByRewriteRule.Id, "SELECT p.id,p.customer_id,p.name,count(*) FROM lab.pairs p GROUP BY p.id,p.customer_id,p.name"),
                (InnerOrderByRewriteRule.Id, "SELECT count(*),max(id) FROM (SELECT id FROM lab.orders ORDER BY id) q"),
                (ExistsSimplificationRewriteRule.Id, "SELECT c.id FROM lab.customers c WHERE EXISTS (SELECT o.id FROM lab.orders o WHERE o.customer_id=c.id ORDER BY o.id)"),
                (CteInliningRewriteRule.Id, "WITH x AS MATERIALIZED (SELECT id FROM lab.orders) SELECT a.id FROM x a JOIN x b ON a.id=b.id WHERE a.id>1"),
                (UnionAllRewriteRule.Id, "SELECT id,name FROM lab.customers WHERE customer_id=10 UNION SELECT id,name FROM lab.customers WHERE customer_id=20".Replace("SELECT id,name", "SELECT id,name,customer_id")),
                (PreAggregateJoinRewriteRule.Id, AggregationAndStructureRewriteTests.PreAggregate),
                (PreAggregateJoinRewriteRule.Id, "SELECT c.id,c.name,sum(o.amount),min(o.amount),max(o.amount),count(o.amount),avg(o.amount) FROM lab.customers c JOIN lab.orders o ON c.id=o.customer_id GROUP BY c.id,c.name"),
                (PreAggregateJoinRewriteRule.Id, "SELECT p.id,p.customer_id,count(*) FROM lab.pairs p JOIN lab.nonnull_orders o ON p.id=o.id AND p.customer_id=o.customer_id GROUP BY p.id,p.customer_id"),
                (ScalarAggregateJoinRewriteRule.Id, AggregationAndStructureRewriteTests.Scalar),
                (ScalarAggregateJoinRewriteRule.Id, AggregationAndStructureRewriteTests.Scalar.Replace("avg(o.id) FROM lab.orders o WHERE o.customer_id", "avg(other.id) FROM lab.orders other WHERE other.customer_id")),
                (ScalarAggregateJoinRewriteRule.Id, "SELECT c.id,(SELECT sum(o.amount) FROM lab.orders o WHERE c.id=o.customer_id),(SELECT count(o.amount) FROM lab.orders o WHERE c.id=o.customer_id),(SELECT min(o.amount) FROM lab.orders o WHERE c.id=o.customer_id) FROM lab.customers c"),
                (ScalarAggregateJoinRewriteRule.Id, "SELECT p.id,p.customer_id,(SELECT count(*) FROM lab.nonnull_orders o WHERE p.id=o.id AND p.customer_id=o.customer_id) FROM lab.pairs p"),
                ("NOT_IN_EXISTS_REWRITE", "SELECT p.id,p.customer_id FROM lab.pairs p WHERE (p.id,p.customer_id) NOT IN (SELECT o.id,o.customer_id FROM lab.nonnull_orders o)"),
                ("DISTINCT_JOIN_EXISTS_REWRITE", "SELECT DISTINCT p.id,p.customer_id FROM lab.pairs p JOIN lab.nonnull_orders o ON p.id=o.id AND p.customer_id=o.customer_id"),
                ("LEFT_JOIN_ANTI_REWRITE", "SELECT p.id,p.customer_id FROM lab.pairs p LEFT JOIN lab.nonnull_orders o ON p.id=o.id AND p.customer_id=o.customer_id WHERE o.id IS NULL"),
                (DistinctRowNumberRewriteRule.Id, "WITH q AS (SELECT c.name FROM lab.customers c JOIN lab.orders o ON o.customer_id=c.id) SELECT DISTINCT name FROM (SELECT name FROM q) x")
            ];
            foreach (int state in new[] { 0, 1, 2 })
            {
                if (state == 1) await db.ExecuteTestSqlAsync($"TRUNCATE {schema}.orders, {schema}.nonnull_orders, {schema}.payloads");
                if (state == 2) await db.ExecuteTestSqlAsync($"TRUNCATE {schema}.customers, {schema}.pairs");
                foreach (var item in cases)
                {
                    string sql = item.Sql.Replace("lab.", schema + ".");
                    var rewritten = Assert.Single(engine.Suggest(sql).Where(r => r.RuleId == item.Id));
                    await db.AssertEquivalentRowsAsync(sql, rewritten.SuggestedSql);
                    Assert.Equal(await Shape(db, sql), await Shape(db, rewritten.SuggestedSql));
                    if (item.Id == DuplicateOrderByRewriteRule.Id)
                        Assert.Equal(await OrderedIds(db, sql), await OrderedIds(db, rewritten.SuggestedSql));
                }
            }
        }
        finally { await db.ExecuteTestSqlAsync($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
    }

    private static async Task<long[]> OrderedIds(NpgsqlConnection db, string sql)
    {
        await using var command = new NpgsqlCommand(sql, db);
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<long>();
        while (await reader.ReadAsync()) ids.Add(reader.GetInt64(0));
        return ids.ToArray();
    }

    private static async Task<string[]> Shape(NpgsqlConnection db, string sql)
    {
        await using var command = new NpgsqlCommand($"SELECT * FROM ({sql}) q LIMIT 0", db);
        await using var reader = await command.ExecuteReaderAsync();
        return Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetName(i) + ":" + reader.GetDataTypeName(i)).ToArray();
    }
}
