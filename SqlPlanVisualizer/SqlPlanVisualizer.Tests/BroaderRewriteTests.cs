using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class BroaderRewriteTests
{
    [Theory]
    [InlineData("SELECT * FROM lab.t WHERE x+1=5 OR x=9", "ARITHMETIC_EQUALITY_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE NOT (x+1=5)", "ARITHMETIC_EQUALITY_REWRITE")]
    [InlineData("WITH q AS (SELECT * FROM lab.t WHERE x+1=5) SELECT * FROM q", "ARITHMETIC_EQUALITY_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE x+1=5 UNION ALL SELECT * FROM lab.t", "ARITHMETIC_EQUALITY_REWRITE")]
    [InlineData("SELECT * FROM lab.t t JOIN (SELECT 1 AS y) d ON true WHERE t.x+1=5", "ARITHMETIC_EQUALITY_REWRITE")]
    [InlineData("SELECT x FROM lab.t GROUP BY x HAVING x IN (1)", "SINGLETON_IN_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE NOT (x IN (1))", "SINGLETON_IN_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE x IN (NULL)", "SINGLETON_IN_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE x IN ($1)", "SINGLETON_IN_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE x IN (1.25::numeric)", "SINGLETON_IN_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE 1=x OR x=2", "OR_TO_IN_REWRITE")]
    [InlineData("WITH q AS (SELECT x FROM lab.t) SELECT x FROM q WHERE x IN (1,1,2)", "DUPLICATE_IN_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE NOT (name LIKE 'abc')", "LIKE_LITERAL_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE CASE WHEN flag THEN 1 ELSE 0 END = 0", "BOOLEAN_CASE_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE CASE WHEN flag THEN 0 ELSE 1 END = 1", "BOOLEAN_CASE_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE CASE WHEN flag THEN 0 ELSE 1 END = 0", "BOOLEAN_CASE_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE ts::date <> DATE '2024-01-01'", "DATE_CAST_RANGE_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE extract(year FROM ts) <> 2024", "YEAR_RANGE_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE date_trunc('week',ts) = DATE '2024-01-01'", "DATE_TRUNC_RANGE_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE date_trunc('quarter',ts) >= DATE '2024-04-01'", "DATE_TRUNC_RANGE_REWRITE")]
    [InlineData("SELECT * FROM lab.t WHERE date_trunc('hour',ts) <> TIMESTAMP '2024-01-01 12:00:00'", "DATE_TRUNC_RANGE_REWRITE")]
    [InlineData("SELECT t.name,count(*) FROM lab.t t JOIN lab.u u ON t.x=u.x GROUP BY t.name HAVING t.name='A'", "HAVING_GROUP_KEY_REWRITE")]
    [InlineData("WITH q AS (SELECT x FROM lab.t) SELECT * FROM q WHERE (SELECT count(*) FROM lab.t t JOIN lab.u u ON t.x=u.x)>0", "COUNT_EXISTENCE_REWRITE")]
    public void WiderContexts_ProduceExpectedRewrite(string sql, string rule)
    {
        var suggestion = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).Suggest(sql).First(s => s.RuleId == rule);
        Assert.Null(Parser.Parse(suggestion.SuggestedSql).Error);
        Assert.Equal(sql, suggestion.OriginalSql);
        if (rule == "COUNT_EXISTENCE_REWRITE")
            Assert.Single(Assert.Single(new PostgreSqlQueryService().ParseSummary(sql).Statements).CountForExistenceOccurrences);
    }

    [Theory]
    [InlineData("WITH t AS (SELECT 'text' AS x) SELECT * FROM t WHERE x+1=5")]
    [InlineData("SELECT * FROM lab.t t JOIN (SELECT 1 AS x) d ON true WHERE d.x+1=5")]
    [InlineData("SELECT * FROM lab.t t JOIN (SELECT 1 AS x) d ON true WHERE x+1=5")]
    [InlineData("SELECT * FROM lab.t t WHERE EXISTS(SELECT 1 FROM lab.u u WHERE t.x+1=5)")]
    [InlineData("WITH q AS (DELETE FROM lab.t RETURNING *) SELECT * FROM lab.t WHERE x+1=5")]
    public void TypeResolution_NeverUsesCteDerivedOrOuterColumnAsPhysicalLocalColumn(string sql) =>
        Assert.Empty(new ArithmeticEqualityRewriteRule().Suggest(sql));

    [Theory]
    [InlineData("SELECT DISTINCT name FROM customers")]
    [InlineData("SELECT DISTINCT c.name,o.id FROM customers c JOIN orders o ON o.customer_id=c.id")]
    [InlineData("SELECT DISTINCT lower(name) AS n FROM customers ORDER BY n DESC NULLS LAST LIMIT 5 OFFSET 1")]
    [InlineData("SELECT DISTINCT lower(name) FROM customers ORDER BY lower(name)")]
    [InlineData("SELECT DISTINCT name,id FROM customers ORDER BY 2,1 DESC FETCH FIRST 2 ROWS WITH TIES")]
    [InlineData("WITH q AS (SELECT name FROM customers) SELECT DISTINCT name FROM q")]
    [InlineData("SELECT DISTINCT name,count(*) AS n FROM customers GROUP BY name HAVING count(*)>1 ORDER BY n")]
    [InlineData("SELECT DISTINCT name AS n,count(*) AS cnt FROM customers GROUP BY n ORDER BY n")]
    [InlineData("SELECT DISTINCT q.name FROM (SELECT name FROM customers UNION ALL SELECT name FROM archived) q")]
    [InlineData("SELECT DISTINCT c.name,(SELECT count(*) FROM orders o WHERE o.customer_id=c.id) AS cnt FROM customers c")]
    [InlineData("SELECT DISTINCT name,row_number() OVER (ORDER BY id) AS r FROM customers")]
    [InlineData("SELECT DISTINCT 1 AS value")]
    public void Distinct_HandlesCompleteQueryAndExplicitOutput(string sql)
    {
        var result = Assert.Single(new DistinctRowNumberRewriteRule().Suggest(sql));
        Assert.True(result.IsAlternative);
        Assert.False(result.RequiresRelationalMetadata);
        Assert.Contains("AS MATERIALIZED", result.SuggestedSql);
        Assert.Null(Parser.Parse(result.SuggestedSql).Error);
        Assert.Empty(new DistinctRowNumberRewriteRule().Suggest(result.SuggestedSql));
    }

    [Theory]
    [InlineData("SELECT DISTINCT ON (id) id,name FROM t ORDER BY id")]
    [InlineData("SELECT DISTINCT * FROM t")]
    [InlineData("SELECT DISTINCT random() AS r FROM t")]
    [InlineData("SELECT DISTINCT custom.function(name) AS n FROM t")]
    [InlineData("SELECT DISTINCT name FROM t ORDER BY id")]
    [InlineData("SELECT DISTINCT name FROM t LIMIT (SELECT n FROM limits)")]
    [InlineData("WITH q AS (DELETE FROM t RETURNING *) SELECT DISTINCT name FROM q")]
    [InlineData("SELECT DISTINCT name FROM t FOR UPDATE")]
    public void Distinct_RetainsNecessaryGuards(string sql) => Assert.Empty(new DistinctRowNumberRewriteRule().Suggest(sql));

    [Fact]
    public void Stars_RequireCompleteOrderedMetadata()
    {
        var complete = new DatabaseTableMetadata
        {
            Schema = "lab",
            Table = "t",
            TotalColumnCount = 2,
            Columns = [new() { Name = "name" }, new() { Name = "id" }]
        };
        var partial = new DatabaseTableMetadata { Schema = "lab", Table = "t", TotalColumnCount = 3, Columns = complete.Columns };
        const string sql = "SELECT DISTINCT t.* FROM lab.t t ORDER BY 2";
        Assert.Empty(new DistinctRowNumberRewriteRule([partial]).Suggest(sql));
        var suggestion = Assert.Single(new DistinctRowNumberRewriteRule([complete]).Suggest(sql));
        Assert.True(suggestion.RequiresRelationalMetadata);
        Assert.Contains("SELECT t.name, t.id", suggestion.SuggestedSql);
        Assert.Contains("ORDER BY __spv_ranked.__spv_col_1", suggestion.SuggestedSql);
    }

    [Theory]
    [InlineData("SELECT DISTINCT id FROM lab.customers", "REDUNDANT_DISTINCT_REWRITE")]
    [InlineData("WITH q AS (SELECT 1) SELECT DISTINCT c.id FROM lab.customers c", "REDUNDANT_DISTINCT_REWRITE")]
    [InlineData("SELECT c.id FROM lab.customers c WHERE c.id NOT IN (SELECT o.customer_id FROM lab.orders o WHERE o.id>1) OR c.id=1 ORDER BY c.id LIMIT 2", "NOT_IN_EXISTS_REWRITE")]
    [InlineData("SELECT id FROM lab.customers WHERE id NOT IN (SELECT customer_id FROM lab.orders)", "NOT_IN_EXISTS_REWRITE")]
    [InlineData("SELECT c.id FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id WHERE o.id IS NULL AND c.id>1", "LEFT_JOIN_ANTI_REWRITE")]
    [InlineData("SELECT DISTINCT c.id FROM lab.customers c JOIN lab.orders o ON c.id=o.customer_id WHERE c.id>1", "DISTINCT_JOIN_EXISTS_REWRITE")]
    public void RelationalRules_PreserveAdditionalFiltersAndSupportUnaliasedSingleTables(string sql, string id)
    {
        var suggestions = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault([RelationalRewriteTests.Table("customers"), RelationalRewriteTests.Table("orders")])).Suggest(sql);
        var suggestion = Assert.Single(suggestions.Where(s => s.RuleId == id));
        Assert.Null(Parser.Parse(suggestion.SuggestedSql).Error);
    }
}
