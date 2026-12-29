using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests.ParserTests
{
    public class WildcardProjectionPositionTests
    {
        [Theory]
        [InlineData("SELECT o.* FROM orders o;", "o")]
        [InlineData("SELECT order_id FROM orders WHERE order_id = (SELECT a.* FROM archived_orders a LIMIT 1);", "a")]
        [InlineData("SELECT order_id FROM orders WHERE (SELECT a.* FROM archived_orders a LIMIT 1) = order_id;", "a")]
        [InlineData("SELECT order_id FROM orders ORDER BY order_id, (SELECT a.* FROM archived_orders a LIMIT 1);", "a")]
        [InlineData("SELECT COUNT(*) FILTER (WHERE order_id > (SELECT a.* FROM archived_limits a LIMIT 1)) FROM orders;", "a")]
        public void ParseSummary_Wildcard_ReturnsQualifierAndSourceOffset(string sql, string expectedQualifier)
        {
            var summary = new PostgreSqlQueryService().ParseSummary(sql);
            Assert.True(summary.IsSuccess, summary.ErrorMessage);
            var statement = Assert.Single(summary.Statements);
            var occurrence = Assert.Single(statement.WildcardProjections);
            Assert.Equal(expectedQualifier, occurrence.Qualifier);
            Assert.Equal((int?)sql.IndexOf(expectedQualifier + ".*", StringComparison.Ordinal), occurrence.SourceOffset);
        }

        [Theory]
        [InlineData("SELECT o.* FROM orders o WHERE order_id IN (SELECT a.* FROM archived_orders a);", "o", "a")]
        [InlineData("SELECT o.* FROM orders o UNION ALL SELECT a.* FROM archived_orders a;", "o", "a")]
        [InlineData("SELECT order_id FROM orders WHERE order_id IN (SELECT a.* FROM archived_orders a) OR order_id IN (SELECT p.* FROM pending_orders p);", "a", "p")]
        [InlineData("SELECT power((SELECT a.* FROM archived_orders a LIMIT 1), (SELECT p.* FROM pending_orders p LIMIT 1));", "a", "p")]
        public void ParseSummary_TwoWildcards_PreservesBothOccurrences(string sql, string firstQualifier, string secondQualifier)
        {
            var summary = new PostgreSqlQueryService().ParseSummary(sql);
            Assert.True(summary.IsSuccess, summary.ErrorMessage);
            var statement = Assert.Single(summary.Statements);
            Assert.Equal(2, statement.WildcardProjections.Count);

            var first = Assert.Single(statement.WildcardProjections,
                occurrence => occurrence.Qualifier == firstQualifier);
            var second = Assert.Single(statement.WildcardProjections,
                occurrence => occurrence.Qualifier == secondQualifier);
            Assert.Equal(sql.IndexOf(firstQualifier + ".*", StringComparison.Ordinal), first.SourceOffset);
            Assert.Equal(sql.IndexOf(secondQualifier + ".*", StringComparison.Ordinal), second.SourceOffset);

        }
    }
}
