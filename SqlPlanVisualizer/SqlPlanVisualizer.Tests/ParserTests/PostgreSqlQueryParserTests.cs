using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using Xunit;

namespace SqlPlanVisualizer.Tests.ParserTests
{
    public class PostgreSqlQueryParserTests
    {
        [Fact]
        public void Parse_InvalidSql_ThrowsFormatException()
        {

            string sql = "SELEC customer_id FROM customers;";
            PostgreSqlQueryParser parser = new();
            Assert.Throws<FormatException>(() => parser.Parse(sql));
        }
    }
}

