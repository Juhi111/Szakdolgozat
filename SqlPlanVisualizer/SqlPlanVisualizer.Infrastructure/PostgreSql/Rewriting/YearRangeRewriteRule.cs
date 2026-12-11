using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class YearRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "YEAR_RANGE_REWRITE";
    protected override string Title => "Évkinyerés helyett éves időintervallum";
    protected override string Explanation => "Az EXTRACT(YEAR ...) vagy date_part('year', ...) szűrését közvetlen évhatárokkal fejeztük ki.";
    protected override string Preconditions => "Beépített date, timestamp vagy timestamptz oszlop szükséges. Timestamptz esetén a DATE határok és az évkinyerés is a munkamenet időzónáját használják: az összehasonlításnál azonos időzónát használj. Egész évszámot vagy ismert smallint/integer paramétert támogatunk. A paraméteres egyszerű forma 1–9998 közötti évszámra és NULL-ra használható; ezen kívüli értékekre nem ígér eredményegyezést. Történeti időzóna-ugrásoknál a napkezdetet külön ellenőrizd.";
    protected override Node PredicateForRewrite(Node predicate) => OriginalYearPredicate(predicate);
    protected override Node? Rewrite(Node predicate) => BuildRange(predicate, legacy: false);

    internal static Node OriginalYearPredicate(Node predicate)
        => ParameterizedDatePredicate.OriginalGuardedPredicate(predicate, original => BuildRange(original, legacy: true), "int2", "int4");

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
            op = DateCastRangeRewriteRule.Reverse(op);
        }
        if (left?.FuncCall is not { } f || RewriteAst.Name(f) is not ("extract" or "date_part") || f.Args.Count != 2 ||
            f.Over is not null || f.AggFilter is not null || f.AggDistinct || f.AggOrder.Count != 0 ||
            !RewriteAst.Text(f.Args[0], out var part) || !part.Equals("year", StringComparison.OrdinalIgnoreCase) ||
            !RewriteAst.Column(f.Args[1]))
            return null;
        string column = RewriteAst.ColumnSql(f.Args[1]);
        if (ParameterizedDatePredicate.TryParameter(right, ["int2", "int4"], out string parameter))
        {
            string yearValue = legacy ? $"greatest(1, least({parameter}, 9998))" : parameter;
            string lower = $"pg_catalog.make_date({yearValue}, 1, 1)";
            string upper = $"pg_catalog.make_date({yearValue} + 1, 1, 1)";
            string range = ParameterizedDatePredicate.Range(column, op, lower, upper);
            return legacy ? ParameterizedDatePredicate.Guard(predicate, $"{parameter} BETWEEN 1 AND 9998", range)
                : RewriteAst.Expression(range);
        }
        if (!RewriteAst.Integer(right, out int year) || year < 1 || year > 9998)
            return null;
        string start = year.ToString("D4", CultureInfo.InvariantCulture), end = (year + 1).ToString("D4", CultureInfo.InvariantCulture);
        return RewriteAst.Expression(op switch
        {
            "=" => $"{column} >= DATE '{start}-01-01' AND {column} < DATE '{end}-01-01'",
            "<>" => $"{column} < DATE '{start}-01-01' OR {column} >= DATE '{end}-01-01'",
            ">=" => $"{column} >= DATE '{start}-01-01'",
            ">" => $"{column} >= DATE '{end}-01-01'",
            "<" => $"{column} < DATE '{start}-01-01'",
            _ => $"{column} < DATE '{end}-01-01'"
        });
    }
}
