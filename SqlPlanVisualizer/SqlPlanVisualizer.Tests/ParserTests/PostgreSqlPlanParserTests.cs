using Xunit;
using System.Text.Json;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Tests.ParserTests
{
    public class PostgreSqlPlanParserTests
    {
        [Theory]
        [InlineData("[null]")]
        [InlineData("[{\"Plan\":null}]")]
        [InlineData("[{\"Plan\":{\"Node Type\":\"Sort\",\"Plans\":[null]}}]")]
        [InlineData("[{\"Plan\":{\"Node Type\":\"Sort\",\"Plans\":null}}]")]
        public void Parse_NullPlanElements_ThrowJsonException(string json)
        {
            Assert.Throws<JsonException>(() => new PostgreSqlPlanParser().Parse(json));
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
