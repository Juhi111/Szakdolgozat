using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class DateTruncRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "DATE_TRUNC_RANGE_REWRITE";
    protected override string Title => "Dátumcsonkolás helyett közvetlen időintervallum";
    protected override string Explanation => "A napra, hónapra vagy évre csonkolt időbélyeg egyenlőségét zárt alsó és nyílt felső határral fejeztük ki.";
    protected override string Preconditions => "Csak beépített, időzóna nélküli timestamp oszlopra futtatható, ellenőrzött metaadatokkal. A jobb oldal DATE vagy TIMESTAMP literál, az adott időszak pontos kezdete. Timestamptz, egyéni függvény, dinamikus határ és nem egyenlőségi összehasonlítás nem támogatott.";
    protected override Node? Rewrite(Node predicate)
    {
        if (RewriteAst.Op(predicate.AExpr) != "=") return null;
        var left = predicate.AExpr.Lexpr; var right = predicate.AExpr.Rexpr;
        if (right?.FuncCall is not null) (left, right) = (right, left);
        if (left?.FuncCall is not { } f || RewriteAst.Name(f) != "date_trunc" || f.Args.Count != 2 ||
            f.Over is not null || f.AggFilter is not null || f.AggDistinct || f.AggOrder.Count != 0 || f.AggStar || f.AggWithinGroup ||
            !RewriteAst.Text(f.Args[0], out var part) || !RewriteAst.Column(f.Args[1]) || right?.TypeCast is not { } cast ||
            !(RewriteAst.Type(cast.TypeName, "date") || RewriteAst.Type(cast.TypeName, "timestamp")) || !RewriteAst.Text(cast.Arg, out var text)) return null;
        if (!DateTime.TryParseExact(text, ["yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.ffffff"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            start.TimeOfDay != TimeSpan.Zero || start.Year > 9998) return null;
        part = part.ToLowerInvariant();
        if (part is not ("day" or "month" or "year") || part == "month" && start.Day != 1 || part == "year" && (start.Day != 1 || start.Month != 1)) return null;
        var end = part switch { "day" => start.AddDays(1), "month" => start.AddMonths(1), _ => start.AddYears(1) };
        string column = RewriteAst.ColumnSql(f.Args[1]);
        return RewriteAst.Expression($"{column} >= TIMESTAMP '{start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}' AND {column} < TIMESTAMP '{end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}'");
    }
}
