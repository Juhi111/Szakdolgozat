using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests.ParserTests
{
    public class PostgreSqlQueryPathTests
    {
        [Theory]
        [InlineData("SELECT o.* FROM orders o;", "SelectStmt", "o")]
        [InlineData("SELECT order_id FROM orders WHERE order_id = (SELECT a.* FROM archived_orders a LIMIT 1);", "SelectStmt / WhereClause / Rexpr / Subselect", "a")]
        [InlineData("SELECT order_id FROM orders WHERE (SELECT a.* FROM archived_orders a LIMIT 1) = order_id;", "SelectStmt / WhereClause / Lexpr / Subselect", "a")]
        [InlineData("SELECT order_id FROM orders ORDER BY order_id, (SELECT a.* FROM archived_orders a LIMIT 1);", "SelectStmt / SortClause[1] / Node / Subselect", "a")]
        [InlineData("SELECT COUNT(*) FILTER (WHERE order_id > (SELECT a.* FROM archived_limits a LIMIT 1)) FROM orders;", "SelectStmt / TargetList[0] / Val / AggFilter / Rexpr / Subselect", "a")]
        public void ParseSummary_Wildcard_ReturnsTechnicalPath(string sql, string expectedPath, string expectedQualifier)
        {
            var summary = new PostgreSqlQueryService().ParseSummary(sql);
            Assert.True(summary.IsSuccess, summary.ErrorMessage);
            var statement = Assert.Single(summary.Statements);
            var occurrence = Assert.Single(statement.WildcardProjections);
            Assert.Equal(expectedQualifier, occurrence.Qualifier);
            Assert.Equal(expectedPath, occurrence.Location);
            Assert.Equal((int?)sql.IndexOf(expectedQualifier + ".*", StringComparison.Ordinal), occurrence.SourceOffset);
        }

        [Theory]
        [InlineData("SELECT o.* FROM orders o WHERE order_id IN (SELECT a.* FROM archived_orders a);", "o", "SelectStmt", "a", "SelectStmt / WhereClause / Subselect")]
        [InlineData("SELECT o.* FROM orders o UNION ALL SELECT a.* FROM archived_orders a;", "o", "SelectStmt / Larg", "a", "SelectStmt / Rarg")]
        [InlineData("SELECT order_id FROM orders WHERE order_id IN (SELECT a.* FROM archived_orders a) OR order_id IN (SELECT p.* FROM pending_orders p);", "a", "SelectStmt / WhereClause / Args[0] / Subselect", "p", "SelectStmt / WhereClause / Args[1] / Subselect")]
        [InlineData("SELECT power((SELECT a.* FROM archived_orders a LIMIT 1), (SELECT p.* FROM pending_orders p LIMIT 1));", "a", "SelectStmt / TargetList[0] / Val / Args[0] / Subselect", "p", "SelectStmt / TargetList[0] / Val / Args[1] / Subselect")]
        public void ParseSummary_TwoWildcards_ReturnsDistinctBranchPaths(string sql, string firstQualifier, string firstPath, string secondQualifier, string secondPath)
        {
            var summary = new PostgreSqlQueryService().ParseSummary(sql);
            Assert.True(summary.IsSuccess, summary.ErrorMessage);
            var statement = Assert.Single(summary.Statements);
            Assert.Equal(2, statement.WildcardProjections.Count);

            var first = Assert.Single(statement.WildcardProjections,
                occurrence => occurrence.Qualifier == firstQualifier);
            var second = Assert.Single(statement.WildcardProjections,
                occurrence => occurrence.Qualifier == secondQualifier);

            Assert.Equal(firstPath, first.Location);
            Assert.Equal(secondPath, second.Location);
        }
    }
}
