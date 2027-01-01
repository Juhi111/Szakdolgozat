using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Az egészosztásra figyelmeztető elemzés közös, típuskonverziót is felismerő mintája.</summary>
internal static class IntegerDivisionPattern
{
    public static bool IsInteger(Node? node) => RewriteAst.Integer(node, out _) ||
        node?.TypeCast is { } cast && (RewriteAst.Type(cast.TypeName, "int2") || RewriteAst.Type(cast.TypeName, "int4") || RewriteAst.Type(cast.TypeName, "int8"));
    public static bool Matches(A_Expr expression) => RewriteAst.Op(expression) == "/" &&
        (IsInteger(expression.Lexpr) || RewriteAst.IsColumnReference(expression.Lexpr)) &&
        (IsInteger(expression.Rexpr) || RewriteAst.IsColumnReference(expression.Rexpr)) &&
        !(RewriteAst.Integer(expression.Rexpr, out int divisor) && divisor == 0);
}
