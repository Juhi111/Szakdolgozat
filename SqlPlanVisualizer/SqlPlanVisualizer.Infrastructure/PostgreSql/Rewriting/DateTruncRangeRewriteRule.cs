using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Igazolt timestamp oszlop date_trunc feltételéből képez közvetlen időhatárokat.</summary>
public sealed class DateTruncRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "DATE_TRUNC_RANGE_REWRITE";
    protected override string Title => "Dátumcsonkolás helyett közvetlen időintervallum";
    protected override string Explanation => "Az időszak kezdetére csonkolt időbélyeg összehasonlítását zárt alsó és nyílt felső határral fejeztük ki.";
    protected override string Preconditions => "Csak beépített, időzóna nélküli timestamp oszlopra futtatható, ellenőrzött metaadatokkal. A határ DATE/TIMESTAMP literál, ISO alakú dátum vagy időzóna nélküli időbélyeg, illetve ismert date/timestamp paraméter. Paraméternél az időszak kezdetét ellenőrizzük; más értéknél megmarad az eredeti feltétel. Timestamptz és egyéni függvény nem támogatott.";
    /// <summary>Az összehasonlítást az időegységhez illeszkedő alsó és kizáró felső határra fordítja.</summary>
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
            op = RewriteAst.ReverseComparison(op);
        }
        if (left?.FuncCall is not { } f || RewriteAst.GetFunctionName(f) != "date_trunc" || f.Args.Count != 2 ||
            f.Over is not null || f.AggFilter is not null || f.AggDistinct || f.AggOrder.Count != 0 || f.AggStar || f.AggWithinGroup ||
            !RewriteAst.Text(f.Args[0], out var part) || !RewriteAst.IsColumnReference(f.Args[1]))
            return null;
        part = part.ToLowerInvariant();
        string? interval = part switch
        {
            "second" => "1 second",
            "minute" => "1 minute",
            "hour" => "1 hour",
            "day" => "1 day",
            "week" => "7 days",
            "month" => "1 month",
            "quarter" => "3 months",
            "year" => "1 year",
            _ => null
        };
        if (interval is null)
            return null;
        if (DatePredicate.TryParameter(right, ["date", "timestamp"], out string parameter))
        {
            bool dateParameter = RewriteAst.Type(right!.TypeCast.TypeName, "date");
            string type = dateParameter ? "DATE" : "TIMESTAMP";
            // Az intervallumhatár csak a biztonságos tartományból épül; a CASE más bemenetnél az eredetit használja.
            string safeValue = $"greatest({type} '0001-01-01', least({parameter}, {type} '9998-12-31'))";
            string lower = dateParameter ? $"({safeValue})::pg_catalog.timestamp" : safeValue;
            string alignedBoundary = $"pg_catalog.date_trunc('{part}', {lower})" + (dateParameter ? "::pg_catalog.date" : "");
            string condition = $"{parameter} BETWEEN {type} '0001-01-01' AND {type} '9998-12-31' AND {parameter} = {alignedBoundary}";
            return DatePredicate.Guard(predicate, condition,
                DatePredicate.Range(f.Args[1].Deparse().GetValueOrThrow(), op, lower, $"({lower} + INTERVAL '{interval}')"));
        }
        if (!TryBoundary(right, out var start))
            return null;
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
        string column = f.Args[1].Deparse().GetValueOrThrow();
        string lo = "TIMESTAMP '" + start.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "'";
        string hi = "TIMESTAMP '" + end.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "'";
        return PgAst.Expression(DatePredicate.Range(column, op, lo, hi));
    }

    /// <summary>Csak egyértelmű ISO dátumot/időbélyeget olvas; időzónás és DateStyle-függő szöveget nem fogad el.</summary>
    private static bool TryBoundary(Node? node, out DateTime start)
    {
        start = default;
        bool dateOnly = false;
        if (node?.TypeCast is { } cast)
        {
            dateOnly = RewriteAst.Type(cast.TypeName, "date");
            if (!dateOnly && !RewriteAst.Type(cast.TypeName, "timestamp"))
                return false;
            node = cast.Arg;
        }
        // A típus nélküli ISO szöveg a bizonyított TIMESTAMP bal oldalhoz igazodik. Nem fogadunk el időzónát,
        // DateStyle-függő alakot vagy DATE literálba írt időt, amelyet PostgreSQL a konverziókor elhagyna.
        string[] formats = dateOnly ? ["yyyy-MM-dd"] :
            ["yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFF", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFF"];
        return RewriteAst.Text(node, out var text) &&
            DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out start) && start.Year <= 9998;
    }
}
