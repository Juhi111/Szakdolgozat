using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class DateTruncRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "DATE_TRUNC_RANGE_REWRITE";
    protected override string Title => "Dátumcsonkolás helyett közvetlen időintervallum";
    protected override string Explanation => "Az időszak kezdetére csonkolt időbélyeg összehasonlítását zárt alsó és nyílt felső határral fejeztük ki.";
    protected override string Preconditions => "Csak beépített, időzóna nélküli timestamp oszlopra futtatható, ellenőrzött metaadatokkal. A jobb oldal DATE vagy TIMESTAMP literál, az adott időszak pontos kezdete. Timestamptz, egyéni függvény, dinamikus vagy nem időszakkezdő határ nem támogatott.";
    protected override Node? Rewrite(Node predicate)
    {
        var op = RewriteAst.Op(predicate.AExpr);
        if (op is not ("=" or "<>" or "<" or "<=" or ">" or ">="))
            return null;
        var left = predicate.AExpr.Lexpr;
        var right = predicate.AExpr.Rexpr;
        if (right?.FuncCall is not null)
        {
            (left, right) = (right, left);
            op = DateCastRangeRewriteRule.Reverse(op);
        }
        if (left?.FuncCall is not { } f || RewriteAst.Name(f) != "date_trunc" || f.Args.Count != 2 ||
            f.Over is not null || f.AggFilter is not null || f.AggDistinct || f.AggOrder.Count != 0 || f.AggStar || f.AggWithinGroup ||
            !RewriteAst.Text(f.Args[0], out var part) || !RewriteAst.Column(f.Args[1]) || right?.TypeCast is not { } cast ||
            !(RewriteAst.Type(cast.TypeName, "date") || RewriteAst.Type(cast.TypeName, "timestamp")) || !RewriteAst.Text(cast.Arg, out var text))
            return null;
        if (!DateTime.TryParseExact(text, ["yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFF"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            start.Year > 9998)
            return null;
        part = part.ToLowerInvariant();
        bool aligned = part switch
        {
            "second" => start.Ticks % TimeSpan.TicksPerSecond == 0,
            "minute" => start.Ticks % TimeSpan.TicksPerMinute == 0,
            "hour" => start.TimeOfDay.Ticks % TimeSpan.TicksPerHour == 0,
            "day" => start.TimeOfDay == TimeSpan.Zero,
            "week" => start.TimeOfDay == TimeSpan.Zero && start.DayOfWeek == DayOfWeek.Monday,
            "month" => start.TimeOfDay == TimeSpan.Zero && start.Day == 1,
            "quarter" => start.TimeOfDay == TimeSpan.Zero && start.Day == 1 && (start.Month - 1) % 3 == 0,
            "year" => start.TimeOfDay == TimeSpan.Zero && start.Day == 1 && start.Month == 1,
            _ => false
        };
        if (!aligned)
            return null;
        var end = part switch
        {
            "second" => start.AddSeconds(1),
            "minute" => start.AddMinutes(1),
            "hour" => start.AddHours(1),
            "day" => start.AddDays(1),
            "week" => start.AddDays(7),
            "month" => start.AddMonths(1),
            "quarter" => start.AddMonths(3),
            _ => start.AddYears(1)
        };
        string column = RewriteAst.ColumnSql(f.Args[1]);
        string lo = "TIMESTAMP '" + start.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "'";
        string hi = "TIMESTAMP '" + end.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "'";
        return RewriteAst.Expression(op switch
        {
            "=" => $"{column} >= {lo} AND {column} < {hi}",
            "<>" => $"{column} < {lo} OR {column} >= {hi}",
            ">=" => $"{column} >= {lo}",
            ">" => $"{column} >= {hi}",
            "<" => $"{column} < {lo}",
            _ => $"{column} < {hi}"
        });
    }
}
