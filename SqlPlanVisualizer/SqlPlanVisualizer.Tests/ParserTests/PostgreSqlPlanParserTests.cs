using Xunit;
using System.Text.Json;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Tests.ParserTests
{
    public class PostgreSqlPlanParserTests
    {
        // Helyes EXPLAIN JSON tesztelése.
        [Fact]
        public void Parse_ValidNestedPlan_ReturnsPlanWithChild()
        {

            var testJson = "[{\"Plan\":{\"Node Type\": \"Aggregate\",\"Plans\":[{\"Node Type\": \"Seq Scan\", \"Relation Name\": \"orders\"}]}}]";
            var testParser = new PostgreSqlPlanParser();

            var result = testParser.Parse(testJson);
            var explain = Assert.Single(result);
            Assert.NotNull(explain.Plan);
            Assert.Equal("Aggregate", explain.Plan.NodeType);
            Assert.Single(explain.Plan.Plans);
            Assert.Equal("Seq Scan", explain.Plan.Plans[0].NodeType);
            Assert.Equal("orders", explain.Plan.Plans[0].RelationName);
            Assert.Empty(explain.Plan.Plans[0].Plans);
        }

        // Hibás EXPLAIN JSON tesztelése: a gyermekcsomópontból hiányzik a Node Type mező.
        [Fact]
        public void Parse_ChildWithoutNodeType_ThrowsJsonException()
        {

            var testJson = "[{\"Plan\": {\"Node Type\": \"Aggregate\",\"Plans\": [{\"Relation Name\": \"orders\"}]}}]";
            var testParser = new PostgreSqlPlanParser();
            Assert.Throws<JsonException>(() => testParser.Parse(testJson));
        }
    }
}
