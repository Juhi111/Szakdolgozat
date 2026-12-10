using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class DateCastRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "DATE_CAST_RANGE_REWRITE";
    protected override string Title => "Dátumra alakítás helyett napi időintervallum";
    protected override string Explanation => "A dátumra alakított oszlop összehasonlítását közvetlen időhatárokkal fejeztük ki. Az oszlopon így nincs cast, ami segítheti egy megfelelő index használatát.";
    protected override string Preconditions => "Beépített date, timestamp vagy timestamptz oszlopra alkalmazható. A DATE határokat a PostgreSQL az oszloptípusnak megfelelően hasonlítja össze; timestamptz esetén az aktuális munkamenet időzónája számít. Az eredeti és a javasolt SQL-t azonos időzónával hasonlítsd össze. Explicit DATE literált vagy ismert date paramétert támogatunk, BETWEEN esetén is. Paraméternél a szokásos dátumtartományon kívül megmarad az eredeti feltétel; történeti időzóna-ugrásoknál a napkezdetet külön ellenőrizd.";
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
            return Finish(predicate, range, first.Guard, last.Guard);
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
        return Finish(predicate, ParameterizedDatePredicate.Range(RewriteAst.ColumnSql(target), op, bound.Lower, bound.Upper), bound.Guard);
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

    private sealed record DateBound(string Lower, string Upper, string? Guard = null);
    private static bool TryBound(Node? node, out DateBound bound)
    {
        bound = null!;
        if (ParameterizedDatePredicate.TryParameter(node, ["date"], out string parameter))
        {
            // Clamp before arithmetic too, so constant folding cannot overflow on an unselected CASE arm.
            string safeDate = $"greatest(DATE '0001-01-01', least({parameter}, DATE '9998-12-31'))";
            bound = new(safeDate, $"({safeDate} + 1)", $"{parameter} BETWEEN DATE '0001-01-01' AND DATE '9998-12-31'");
            return true;
        }
        if (node?.TypeCast is not { } date || !RewriteAst.Type(date.TypeName, "date") || !RewriteAst.Text(date.Arg, out string text) ||
            !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) || start == DateOnly.MaxValue)
            return false;
        string end = start.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bound = new($"DATE '{text}'", $"DATE '{end}'");
        return true;
    }

    private static Node Finish(Node original, string range, params string?[] guards)
    {
        var conditions = guards.Where(condition => condition is not null).Distinct().ToArray();
        return conditions.Length == 0 ? RewriteAst.Expression(range) :
            ParameterizedDatePredicate.Guard(original, string.Join(" AND ", conditions.Select(condition => "(" + condition + ")")), range);
    }
}
