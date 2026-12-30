using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests.ParserTests;

public class CartesianConnectionTests
{
    [Theory]
    [InlineData("SELECT * FROM a, b WHERE a.x > 5")]
    [InlineData("SELECT * FROM a, b WHERE a.x > 5 AND b.y < 10")]
    [InlineData("SELECT * FROM a, b WHERE a.id = b.id OR a.enabled = true")]
    [InlineData("SELECT * FROM a, b WHERE a.enabled IS NULL")]
    [InlineData("SELECT * FROM a, b WHERE true")]
    [InlineData("SELECT * FROM a, b WHERE (a.id = b.id AND false) OR a.x > 5")]
    public void SeparateSources_WithOnlyLocalOrOptionalConnections_AreReported(string sql)
    {
        var statement = Parse(sql);
        var occurrence = Assert.Single(statement.PossibleCartesianProducts);
        Assert.Equal(2, occurrence.DisconnectedGroups.Count);
        var finding = Assert.Single(new PossibleCartesianProductRule().Analyze(statement));
        Assert.DoesNotContain("nem tartozik WHERE", finding.Description);
        Assert.Contains("Különálló táblacsoportok", finding.Description);
    }

    [Theory]
    [InlineData("SELECT * FROM a, b WHERE a.id = b.id AND a.x > 5")]
    [InlineData("SELECT * FROM a, b, c WHERE a.id = b.id AND b.id = c.id")]
    [InlineData("SELECT * FROM a, b WHERE a.id = b.id OR a.code = b.code")]
    [InlineData("SELECT * FROM a, b, c WHERE (a.id = b.id OR a.id = c.id) AND b.id = c.id")]
    [InlineData("SELECT * FROM a, b, c WHERE (a.id = b.id AND b.id = c.id) OR (a.id = c.id AND c.id = b.id)")]
    [InlineData("SELECT * FROM a, b WHERE false")]
    [InlineData("SELECT * FROM a, b WHERE a.x > 5 AND false")]
    [InlineData("SELECT * FROM a, b WHERE a.id = b.id OR false")]
    [InlineData("SELECT * FROM a, b WHERE a.id = b.id OR NULL")]
    [InlineData("SELECT * FROM a, b WHERE a.start_at < b.end_at")]
    public void EveryPossibleBranchConnectsTheSources_OrCannotMatch_IsNotReported(string sql)
    {
        Assert.Empty(Parse(sql).PossibleCartesianProducts);
    }

    [Fact]
    public void DisconnectedComponent_ShowsTheJoinedTablesAsOneGroup()
    {
        const string sql = "SELECT * FROM public.customers c, orders o, products p WHERE c.id = o.customer_id AND p.active = true";
        var occurrence = Assert.Single(Parse(sql).PossibleCartesianProducts);
        Assert.Equal(new[] { "public.customers AS c", "orders AS o" }, occurrence.DisconnectedGroups[0]);
        Assert.Equal(new[] { "products AS p" }, occurrence.DisconnectedGroups[1]);
        Assert.Equal(sql.IndexOf("public.customers", StringComparison.Ordinal), occurrence.SourceOffset);
    }

    [Theory]
    [InlineData("SELECT * FROM a, b WHERE id = b.id")]
    [InlineData("SELECT * FROM a, b WHERE custom_match(a.id, b.id)")]
    [InlineData("SELECT * FROM a, b WHERE EXISTS (SELECT 1 FROM c WHERE c.id = a.id AND c.id = b.id)")]
    [InlineData("SELECT * FROM a, b WHERE NOT (a.id = b.id)")]
    [InlineData("SELECT count(*) FROM a, b HAVING count(*) > 5")]
    [InlineData("SELECT * FROM a, (SELECT * FROM b) sub WHERE a.x > 5")]
    [InlineData("SELECT * FROM a LEFT JOIN b ON a.id = b.id, c WHERE c.x > 5")]
    [InlineData("SELECT * FROM first_schema.orders, second_schema.orders WHERE orders.id > 5")]
    [InlineData("SELECT * FROM a x, b WHERE a.id > 5")]
    public void UnsupportedOrAmbiguousScope_DoesNotClaimAMissingConnection(string sql)
    {
        Assert.Empty(Parse(sql).PossibleCartesianProducts);
    }

    [Theory]
    [InlineData("SELECT * FROM first_schema.orders, second_schema.orders WHERE first_schema.orders.id = second_schema.orders.id")]
    [InlineData("SELECT * FROM a x, a y WHERE x.id = y.id")]
    [InlineData("SELECT * FROM a \"x.y\", b x WHERE \"x.y\".id = x.id")]
    public void ExactQualifiedNames_KeepSchemasAndQuotedAliasesDistinct(string sql)
    {
        Assert.Empty(Parse(sql).PossibleCartesianProducts);
    }

    [Fact]
    public void CorrelatedSubquery_DoesNotBorrowAConnectionFromItsParent()
    {
        const string sql = "SELECT * FROM parent p WHERE EXISTS (SELECT 1 FROM a, b WHERE a.id = p.id AND b.id = p.id)";
        Assert.Empty(Parse(sql).PossibleCartesianProducts);
    }

    [Fact]
    public void NestedSelect_IsAssessedInItsOwnScope()
    {
        const string sql = "SELECT * FROM a, b WHERE a.id = b.id AND EXISTS (SELECT 1 FROM c, d WHERE c.id > 5)";
        var occurrence = Assert.Single(Parse(sql).PossibleCartesianProducts);
        Assert.Equal(new[] { "c", "d" }, occurrence.Relations);
    }

    [Fact]
    public void RepeatedConnectionsDoNotHideALaterDisconnectedAlternative()
    {
        var alternatives = Enumerable.Repeat("a.id = b.id", 70).Append("a.enabled = true");
        string sql = $"SELECT * FROM a, b WHERE {string.Join(" OR ", alternatives)}";
        var occurrence = Assert.Single(Parse(sql).PossibleCartesianProducts);
        Assert.Equal(2, occurrence.DisconnectedGroups.Count);
    }

    [Fact]
    public void TooManyBooleanAlternatives_AreSkipped()
    {
        var sources = Enumerable.Range(0, 7).Select(i => $"table_{i} t{i}");
        var filters = Enumerable.Range(1, 6).Select(i => $"(t0.id = t{i}.id OR t{i}.active = true)");
        string sql = $"SELECT * FROM {string.Join(", ", sources)}, other o WHERE {string.Join(" AND ", filters)} AND (t0.id = o.id OR o.active = true)";
        Assert.Empty(Parse(sql).PossibleCartesianProducts);
    }

    private static SqlStatementSummary Parse(string sql)
    {
        var parsed = new PostgreSqlQueryService().ParseSummary(sql);
        Assert.True(parsed.IsSuccess, parsed.ErrorMessage);
        return Assert.Single(parsed.Statements);
    }
}
