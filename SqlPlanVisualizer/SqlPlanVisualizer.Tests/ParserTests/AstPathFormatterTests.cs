using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using Xunit;

namespace SqlPlanVisualizer.Tests.ParserTests;

public class AstPathFormatterTests
{
    [Fact]
    public void Format_ProjectionColumn_ContainsQueryAndTargetContext()
    {
        var parsed = new PostgreSqlQueryParser().Parse("SELECT a, b FROM orders");
        var visit = parsed.Stmts[0].Walk().Single(v => v.Node is ColumnRef c && c.Fields[0].String.Sval == "b");
        Assert.Equal("SelectStmt / TargetList[1] / Val", new AstPathFormatter().Format(visit));
    }

    [Fact]
    public void Format_TargetListItem_ContainsItsIndex()
    {
        var parsed = new PostgreSqlQueryParser().Parse("SELECT a, b FROM orders");
        var visit = parsed.Stmts[0].Walk().Single(v => v.Node is ResTarget && v.Index == 1);
        Assert.Equal("SelectStmt / TargetList[1]", new AstPathFormatter().Format(visit));
    }
}
