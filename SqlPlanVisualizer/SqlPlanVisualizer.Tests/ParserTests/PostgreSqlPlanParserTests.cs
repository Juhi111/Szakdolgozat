using Xunit;
using System.Text.Json;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Tests.ParserTests
{
    public class PostgreSqlPlanParserTests
    {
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
