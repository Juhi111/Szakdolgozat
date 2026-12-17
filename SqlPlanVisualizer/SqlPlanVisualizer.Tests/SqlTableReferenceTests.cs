using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class SqlTableReferenceTests
{
    [Theory]
    [InlineData("SELECT * FROM lab.orders o JOIN lab.orders p ON o.id=p.id", "lab.orders")]
    [InlineData("WITH orders AS (SELECT * FROM orders) SELECT * FROM orders", "orders")]
    [InlineData("WITH first AS (SELECT * FROM orders), orders AS (SELECT * FROM first) SELECT * FROM orders", "orders")]
    [InlineData("WITH RECURSIVE first AS (SELECT * FROM orders), orders AS (SELECT 1) SELECT * FROM first", "")]
    [InlineData("WITH RECURSIVE orders(n) AS (SELECT 1 UNION ALL SELECT n+1 FROM orders WHERE n<3) SELECT * FROM orders", "")]
    [InlineData("WITH orders AS (SELECT * FROM lab.orders), second AS (SELECT * FROM orders) SELECT * FROM second", "lab.orders")]
    [InlineData("WITH orders AS (SELECT 1) SELECT * FROM lab.orders", "lab.orders")]
    [InlineData("SELECT * FROM orders WHERE EXISTS (WITH orders AS (SELECT 1) SELECT * FROM orders)", "orders")]
    [InlineData("SELECT * FROM (WITH orders AS (SELECT 1) SELECT * FROM orders) a, (SELECT * FROM orders) b", "orders")]
    [InlineData("WITH orders AS (SELECT 1) SELECT * FROM (WITH orders AS (SELECT * FROM orders) SELECT * FROM orders) q", "")]
    [InlineData("WITH orders AS (WITH orders AS (SELECT * FROM orders) SELECT * FROM orders) SELECT * FROM orders", "orders")]
    [InlineData("WITH orders AS (SELECT 1) SELECT * FROM orders; SELECT * FROM orders", "orders")]
    [InlineData("WITH \"Orders\" AS (SELECT 1) SELECT * FROM orders", "orders")]
    [InlineData("WITH \"Árvíz🙂\" AS (SELECT * FROM \"Árvíz🙂\") SELECT * FROM \"Árvíz🙂\"", "Árvíz🙂")]
    [InlineData("SELECT * FROM lab.orders o FOR UPDATE OF o", "lab.orders")]
    [InlineData("WITH moved AS (DELETE FROM lab.orders RETURNING *) INSERT INTO lab.archive SELECT * FROM moved", "lab.archive|lab.orders")]
    public void MetadataReferencesRespectCteVisibilityAndStatementBoundaries(string sql, string expected)
    {
        var references = RelationalRewriteRule.TableReferences(sql);
        Assert.Equal(expected, string.Join("|", references.Select(r => r.Schema is null ? r.Table : r.Schema + "." + r.Table).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void ReferencesPreserveParserNodesAliasesRolesAndStatementIndexes()
    {
        var parsed = new PostgreSqlQueryParser().Parse("SELECT * FROM lab.orders o; UPDATE lab.orders SET id=1");
        var tables = SqlTableReferences.Read(parsed);
        Assert.Equal(2, tables.Count);
        Assert.Same(parsed.Stmts[0].Stmt.SelectStmt.FromClause[0].RangeVar, tables[0].Node);
        Assert.Equal("o", tables[0].Alias);
        Assert.Equal(TableRole.Read, tables[0].Role);
        Assert.Equal(TableRole.Write, tables[1].Role);
        Assert.NotEqual(tables[0].StatementIndex, tables[1].StatementIndex);
    }

    [Fact]
    public void CteClassificationDoesNotConfuseStructurallyIdenticalNodesOrMutateInput()
    {
        var parsed = new PostgreSqlQueryParser().Parse("WITH orders AS (SELECT * FROM orders) SELECT * FROM orders");
        var before = parsed.Clone();
        var tables = SqlTableReferences.Read(parsed);
        Assert.Equal(2, tables.Count);
        Assert.Single(tables.Where(table => table.IsCte));
        Assert.Single(tables.Where(table => !table.IsCte));
        Assert.Equal(before, parsed);
        Assert.Equal(tables, SqlTableReferences.Read(parsed));
    }

    [Theory]
    [InlineData("WITH customers AS (SELECT DISTINCT c.id FROM customers c) SELECT * FROM customers")]
    [InlineData("WITH first AS (SELECT DISTINCT c.id FROM customers c), customers AS (SELECT id FROM first) SELECT * FROM customers")]
    [InlineData("SELECT DISTINCT c.id FROM customers c WHERE EXISTS (WITH customers AS (SELECT 1) SELECT * FROM customers)")]
    public void SchemaResolutionPinsOnlyPhysicalReferences(string sql)
    {
        var table = RelationalRewriteTests.Table("customers").WithResolvedReferences([new(null, "customers")]);
        var suggestion = Assert.Single(RelationalRewriteTests.Suggest(sql, table));
        var references = SqlTableReferences.Read(new PostgreSqlQueryParser().Parse(suggestion.SuggestedSql));
        Assert.Equal("lab", Assert.Single(references.Where(r => !r.IsCte)).Schema);
        Assert.All(references.Where(r => r.IsCte), reference => Assert.Null(reference.Schema));
        Assert.DoesNotContain("DISTINCT", suggestion.SuggestedSql);
    }

    [Theory]
    [InlineData("WITH orders AS (SELECT * FROM orders o WHERE extract(year FROM o.created_at)=2024) SELECT * FROM orders", true)]
    [InlineData("WITH orders AS (SELECT created_at FROM lab.events) SELECT * FROM orders o WHERE extract(year FROM o.created_at)=2024", false)]
    [InlineData("SELECT * FROM orders o WHERE extract(year FROM o.created_at)=2024 AND EXISTS (WITH orders AS (SELECT 1) SELECT * FROM orders)", true)]
    public void TypeChecksUseOnlyTheVisiblePhysicalTable(string sql, bool expected)
    {
        var suggestions = new YearRangeRewriteRule().Suggest(sql).ToArray();
        Assert.Equal(expected ? 1 : 0, suggestions.Length);
        if (expected) Assert.Equal(new DatabaseColumnReference(null, "orders", "created_at"), suggestions[0].MetadataRequirement!.Column);
    }

    [Theory]
    [InlineData("WITH customers AS (SELECT id FROM lab.orders) SELECT DISTINCT * FROM customers", false)]
    [InlineData("SELECT DISTINCT * FROM customers WHERE EXISTS (WITH customers AS (SELECT 1) SELECT * FROM customers)", true)]
    public void StarExpansionUsesTheCteScopeAndKeepsTheSharedInputUnchanged(string sql, bool expected)
    {
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        var before = parsed.Clone();
        var columns = RelationalRewriteTests.Table("customers").Columns;
        var table = new DatabaseTableMetadata { Schema = "lab", Table = "customers", Columns = columns, TotalColumnCount = columns.Count };
        var rule = new DistinctRowNumberRewriteRule([table]) { ReadInput = _ => parsed };
        Assert.Equal(expected ? 1 : 0, rule.Suggest(sql).Count);
        Assert.Equal(before, parsed);
    }
}
