using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Az IN-listák és az azonos oszlophoz tartozó konstans összehasonlítások közös felismerője.</summary>
internal static class ListPredicatePattern
{
    /// <summary>Egyszerű oszlop IN/NOT IN listáját olvassa ki, homogén, nem NULL egész/szöveg értékekkel.</summary>
    public static bool InList(Node node, out A_Expr expression, out List<Node> values)
    {
        expression = node.AExpr!;
        values = expression?.Rexpr?.List?.Items.ToList() ?? new();
        return expression?.Kind == A_Expr_Kind.AexprIn && expression.Name.Count == 1 &&
            expression.Name[0].String?.Sval is "=" or "<>" && RewriteAst.IsColumnReference(expression.Lexpr) && RewriteAst.Homogeneous(values);
    }
    public static bool OrEquals(Node node, out Node column, out List<Node> values) =>
        Comparisons(node, BoolExprType.OrExpr, "=", out column, out values);

    /// <summary>Az összes logikai ágnak ugyanazt az oszlopot kell azonos fajtájú konstanshoz hasonlítania.</summary>
    public static bool Comparisons(Node node, BoolExprType connector, string op, out Node column, out List<Node> values)
    {
        column = null!;
        values = new();
        if (node.BoolExpr is not { } boolean || boolean.Boolop != connector || boolean.Args.Count < 2)
            return false;
        foreach (var arg in boolean.Args)
        {
            if (!Comparison(arg, op, out var left, out var right)) return false;
            if (column is not null && !RewriteAst.SameColumn(column, left))
                return false;
            column = left;
            values.Add(right);
        }
        return RewriteAst.Homogeneous(values);
    }
    /// <summary>A konstans–oszlop fordított sorrendet is oszlop–konstans alakra hozza.</summary>
    public static bool Comparison(Node node, string op, out Node column, out Node value)
    {
        column = value = null!;
        if (node.AExpr is not { } expression || RewriteAst.Op(expression) != op) return false;
        column = expression.Lexpr; value = expression.Rexpr;
        if (RewriteAst.Literal(column) && RewriteAst.IsColumnReference(value)) (column, value) = (value, column);
        return RewriteAst.IsColumnReference(column) && RewriteAst.Literal(value);
    }
    public static int? Offset(Node node) => node.AExpr is { Location: >= 0 } e ? e.Location :
        node.BoolExpr is { Location: >= 0 } b ? b.Location : null;
}
