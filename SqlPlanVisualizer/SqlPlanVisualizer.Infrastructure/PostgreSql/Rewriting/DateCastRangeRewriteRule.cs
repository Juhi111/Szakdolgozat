using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class DateCastRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "DATE_CAST_RANGE_REWRITE";
    protected override string Title => "Dátumra alakítás helyett napi időintervallum";
    protected override string Explanation => "A dátumra alakított oszlop összehasonlítását közvetlen időhatárokkal fejeztük ki. Az oszlopon így nincs cast, ami segítheti egy megfelelő index használatát.";
    protected override string Preconditions => "Beépített date, timestamp vagy timestamptz oszlophoz, DATE literállal vagy ismert date paraméterrel használható, BETWEEN esetén is. Véges dátumot adj meg, amelyhez a következő nap is létezik; az infinity értékek nem támogatottak. Időzónás oszlopnál azonos időzónával hasonlítsd össze a változatokat; a napkezdetet érintő óraátállítás külön ellenőrzést igényel.";
    internal static string Reverse(string op) => op switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", _ => op };

    protected override Node? Rewrite(Node predicate)
    {
        var expression = predicate.AExpr;
        if (expression?.Kind == A_Expr_Kind.AexprBetween && DateColumn(expression.Lexpr) is { } betweenColumn &&
            expression.Rexpr?.List?.Items is { Count: 2 } bounds &&
            TryBound(bounds[0], out var first) && TryBound(bounds[1], out var last))
        {
            string column = RewriteAst.ColumnSql(betweenColumn);
            string range = $"{column} >= {first.Lower} AND {column} < {last.Upper}";
            return RewriteAst.Expression(range);
        }
        string op = RewriteAst.Op(expression);
        if (op is not ("=" or "<>" or "<" or "<=" or ">" or ">="))
            return null;
        Node? left = expression!.Lexpr, right = expression.Rexpr;
        if (DateColumn(left) is null && DateColumn(right) is not null)
        {
            (left, right) = (right, left);
            op = Reverse(op);
        }
        if (DateColumn(left) is not { } target || !TryBound(right, out var bound))
            return null;
        return RewriteAst.Expression(ParameterizedDatePredicate.Range(RewriteAst.ColumnSql(target), op, bound.Lower, bound.Upper));
    }

    private static Node? DateColumn(Node? node)
    {
        if (node?.TypeCast is { } cast && RewriteAst.Type(cast.TypeName, "date") && RewriteAst.Column(cast.Arg))
            return cast.Arg;
        if (node?.FuncCall is { } function && RewriteAst.Name(function) == "date" && function.Args.Count == 1 &&
            function.Over is null && function.AggFilter is null && !function.AggDistinct && function.AggOrder.Count == 0 &&
            !function.AggStar && !function.AggWithinGroup && RewriteAst.Column(function.Args[0]))
            return function.Args[0];
        return null;
    }

    private sealed record DateBound(string Lower, string Upper);
    private static bool TryBound(Node? node, out DateBound bound)
    {
        bound = null!;
        if (ParameterizedDatePredicate.TryParameter(node, ["date"], out string parameter))
        {
            // The declared contract is finite dates with a representable following day.
            // Keeping DATE bounds also avoids an unnecessary conversion to TIMESTAMP.
            bound = new(parameter, $"({parameter} + 1)");
            return true;
        }
        if (node?.TypeCast is not { } date || !RewriteAst.Type(date.TypeName, "date") || !RewriteAst.Text(date.Arg, out string text) ||
            !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) || start == DateOnly.MaxValue)
            return false;
        string end = start.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bound = new($"DATE '{text}'", $"DATE '{end}'");
        return true;
    }
}
