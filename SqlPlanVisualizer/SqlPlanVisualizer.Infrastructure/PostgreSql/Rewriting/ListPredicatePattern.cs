using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

internal static class ListPredicatePattern
{
    public static bool InList(Node node, out A_Expr expression, out List<Node> values)
    {
        expression = node.AExpr!;
        values = expression?.Rexpr?.List?.Items.ToList() ?? new();
        return expression?.Kind == A_Expr_Kind.AexprIn && expression.Name.Count == 1 &&
            expression.Name[0].String?.Sval is "=" or "<>" && RewriteAst.Column(expression.Lexpr) && RewriteAst.Homogeneous(values);
    }
    public static bool OrEquals(Node node, out Node column, out List<Node> values)
    {
        column = null!;
        values = new();
        if (node.BoolExpr is not { Boolop: BoolExprType.OrExpr } boolean || boolean.Args.Count < 2)
            return false;
        foreach (var arg in boolean.Args)
        {
            var e = arg.AExpr;
            if (RewriteAst.Op(e) != "=")
                return false;
            Node left = e!.Lexpr, right = e.Rexpr;
            if (RewriteAst.Literal(left) && RewriteAst.Column(right))
                (left, right) = (right, left);
            if (!RewriteAst.Column(left) || !RewriteAst.Literal(right))
                return false;
            if (column is not null && !RewriteAst.SameColumn(column, left))
                return false;
            column = left;
            values.Add(right);
        }
        return RewriteAst.Homogeneous(values);
    }
    public static int? Offset(Node node) => node.AExpr is { Location: >= 0 } e ? e.Location :
        node.BoolExpr is { Location: >= 0 } b ? b.Location : null;
}
