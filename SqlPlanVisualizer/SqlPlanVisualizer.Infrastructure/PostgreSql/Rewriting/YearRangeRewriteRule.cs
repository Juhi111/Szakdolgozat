using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Az EXTRACT/date_part évszűrését az év eleje és a következő év eleje közé helyezi.</summary>
public sealed class YearRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "YEAR_RANGE_REWRITE";
    protected override string Title => "Évkinyerés helyett éves időintervallum";
    protected override string Explanation => "Az EXTRACT(YEAR ...) vagy date_part('year', ...) szűrését közvetlen évhatárokkal fejeztük ki.";
    protected override string Preconditions => "Beépített date, timestamp vagy timestamptz oszlop szükséges. Timestamptz esetén a DATE határok és az évkinyerés is a munkamenet időzónáját használják: az összehasonlításnál azonos időzónát használj. Egész évszámot vagy ismert smallint/integer paramétert támogatunk. A paraméteres egyszerű forma 1–9998 közötti évszámra és NULL-ra használható; ezen kívüli értékekre nem ígér eredményegyezést. Történeti időzóna-ugrásoknál a napkezdetet külön ellenőrizd.";
    protected override Node PredicateForRewrite(Node predicate) => OriginalYearPredicate(predicate);
    protected override Node? Rewrite(Node predicate) => BuildRange(predicate, legacy: false);

    /// <summary>A korábbi generátor pontos évszűrő CASE-ét bontja vissza; felhasználói CASE-t nem egyszerűsít találgatással.</summary>
    internal static Node OriginalYearPredicate(Node predicate)
        => DatePredicate.OriginalGuardedPredicate(predicate, original => BuildRange(original, legacy: true), "int2", "int4");

    /// <summary>A megadott egész évhez január 1-i határokat készít, megfordított összehasonlításnál az operátorral együtt.</summary>
    private static Node? BuildRange(Node predicate, bool legacy)
    {
        var e = predicate.AExpr;
        string op = RewriteAst.Op(e);
        if (op is not ("=" or "<>" or "<" or "<=" or ">" or ">="))
            return null;
        Node left = e!.Lexpr, right = e.Rexpr;
        if (left?.FuncCall is null && right?.FuncCall is not null)
        {
            (left, right) = (right, left);
            op = RewriteAst.ReverseComparison(op);
        }
        if (left?.FuncCall is not { } f || RewriteAst.GetFunctionName(f) is not ("extract" or "date_part") || f.Args.Count != 2 ||
            f.Over is not null || f.AggFilter is not null || f.AggDistinct || f.AggOrder.Count != 0 ||
            !RewriteAst.Text(f.Args[0], out var part) || !part.Equals("year", StringComparison.OrdinalIgnoreCase) ||
            !RewriteAst.IsColumnReference(f.Args[1]))
            return null;
        string column = f.Args[1].Deparse().GetValueOrThrow();
        if (DatePredicate.TryParameter(right, ["int2", "int4"], out string parameter))
        {
            string yearValue = legacy ? $"greatest(1, least({parameter}, 9998))" : parameter;
            string lower = $"pg_catalog.make_date({yearValue}, 1, 1)";
            string upper = $"pg_catalog.make_date({yearValue} + 1, 1, 1)";
            string range = DatePredicate.Range(column, op, lower, upper);
            return legacy ? DatePredicate.Guard(predicate, $"{parameter} BETWEEN 1 AND 9998", range)
                : PgAst.Expression(range);
        }
        if (!RewriteAst.Integer(right, out int year) || year < 1 || year > 9998)
            return null;
        string start = year.ToString("D4", CultureInfo.InvariantCulture), end = (year + 1).ToString("D4", CultureInfo.InvariantCulture);
        return PgAst.Expression(DatePredicate.Range(column, op, $"DATE '{start}-01-01'", $"DATE '{end}-01-01'"));
    }
}
