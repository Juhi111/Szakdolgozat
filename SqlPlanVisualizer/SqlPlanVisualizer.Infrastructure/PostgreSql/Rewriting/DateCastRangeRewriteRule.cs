using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Az oszlop DATE konverzióját napi intervallumhatárokra cseréli.</summary>
public sealed class DateCastRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "DATE_CAST_RANGE_REWRITE";
    protected override string Title => "Dátumra alakítás helyett napi időintervallum";
    protected override string Explanation => "A dátumra alakított oszlop összehasonlítását közvetlen időhatárokkal fejeztük ki. Az oszlopon így nincs cast, ami segítheti egy megfelelő index használatát.";
    protected override string Preconditions => "Beépített date, timestamp vagy timestamptz oszlophoz, DATE literállal, 'YYYY-MM-DD' alakú dátummal vagy ismert date paraméterrel használható, BETWEEN esetén is. Véges dátumot adj meg, amelyhez a következő nap is létezik; az infinity értékek nem támogatottak. Időzónás oszlopnál azonos időzónával hasonlítsd össze a változatokat; a napkezdetet érintő óraátállítás külön ellenőrzést igényel.";

    protected override Node PredicateForRewrite(Node predicate) => OriginalDatePredicate(predicate);
    protected override Node? Rewrite(Node predicate) => BuildRange(predicate, legacy: false);

    // Csak a szabály korábbi változata által előállított pontos CASE-mintát bontjuk ki.
    // A visszaadott feltételből oldjuk fel az egyetlen forrásoszlopot és keressük a tesztértékeket is.
    internal static Node OriginalDatePredicate(Node predicate)
        => DatePredicate.OriginalGuardedPredicate(predicate, original => BuildRange(original, legacy: true), "date");

    /// <summary>DATE-oszlopkonverziót és támogatott határt keres; a legacy ág kizárólag korábbi generált SQL felismerését szolgálja.</summary>
    private static Node? BuildRange(Node predicate, bool legacy)
    {
        var expression = predicate.AExpr;
        if (expression?.Kind == A_Expr_Kind.AexprBetween && DateColumn(expression.Lexpr) is { } betweenColumn &&
            expression.Rexpr?.List?.Items is { Count: 2 } bounds &&
            TryBound(bounds[0], legacy, out var first) && TryBound(bounds[1], legacy, out var last))
        {
            string column = betweenColumn.Deparse().GetValueOrThrow();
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
            op = RewriteAst.ReverseComparison(op);
        }
        if (DateColumn(left) is not { } target || !TryBound(right, legacy, out var bound))
            return null;
        return Finish(predicate, DatePredicate.Range(target.Deparse().GetValueOrThrow(), op, bound.Lower, bound.Upper), bound.Guard);
    }

    /// <summary>Az oszlop::date és date(oszlop) szokásos alakjából visszaadja a forrásoszlopot.</summary>
    private static Node? DateColumn(Node? node)
    {
        if (node?.TypeCast is { } cast && RewriteAst.Type(cast.TypeName, "date") && RewriteAst.IsColumnReference(cast.Arg))
            return cast.Arg;
        if (node?.FuncCall is { } function && RewriteAst.GetFunctionName(function) == "date" && function.Args.Count == 1 &&
            function.Over is null && function.AggFilter is null && !function.AggDistinct && function.AggOrder.Count == 0 &&
            !function.AggStar && !function.AggWithinGroup && RewriteAst.IsColumnReference(function.Args[0]))
            return function.Args[0];
        return null;
    }

    private sealed record DateBound(string Lower, string Upper, string? Guard = null);
    /// <summary>Literálhoz kiszámolja a következő napot, típusos paraméterhez SQL-kifejezést készít.</summary>
    private static bool TryBound(Node? node, bool legacy, out DateBound bound)
    {
        bound = null!;
        if (DatePredicate.TryParameter(node, ["date"], out string parameter))
        {
            if (legacy)
            {
                string safeDate = $"greatest(DATE '0001-01-01', least({parameter}, DATE '9998-12-31'))";
                bound = new(safeDate, $"({safeDate} + 1)", $"{parameter} BETWEEN DATE '0001-01-01' AND DATE '9998-12-31'");
                return true;
            }
            // A feltétel véges dátumot vár, amelynek következő napja még ábrázolható.
            // A DATE határok megtartásával a felesleges TIMESTAMP-konverziót is elkerüljük.
            bound = new(parameter, $"({parameter} + 1)");
            return true;
        }
        // A puszta szöveget itt a másik operandus DATE típusa határozza meg. Más explicit típust nem hagyunk el.
        var literal = node?.TypeCast is { } date ? RewriteAst.Type(date.TypeName, "date") ? date.Arg : null : node;
        if (!RewriteAst.Text(literal, out string text) ||
            !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) || start == DateOnly.MaxValue)
            return false;
        string end = start.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bound = new($"DATE '{text}'", $"DATE '{end}'");
        return true;
    }

    /// <summary>Normál esetben közvetlen tartományt ad; a régi minta újraépítéséhez szükség esetén CASE-védelmet készít.</summary>
    private static Node Finish(Node original, string range, params string?[] guards)
    {
        var conditions = guards.Where(condition => condition is not null).Distinct().ToArray();
        return conditions.Length == 0 ? PgAst.Expression(range) :
            DatePredicate.Guard(original, string.Join(" AND ", conditions.Select(condition => "(" + condition + ")")), range);
    }
}
