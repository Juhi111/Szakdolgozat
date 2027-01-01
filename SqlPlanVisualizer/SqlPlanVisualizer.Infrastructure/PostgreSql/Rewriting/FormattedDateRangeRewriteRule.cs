using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Csak rögzített, számos dátumformátumokat kezel; az időszámítás nélküli formátumnál mindkét korszakot megtartja.</summary>
public sealed class FormattedDateRangeRewriteRule : PredicateRewriteRule
{
    public const string Id = "TO_CHAR_DATE_RANGE_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Dátumformázás helyett időszakhatárok";
    protected override string Explanation => "A dátum szöveggé alakítása helyett közvetlenül a keresett évre, hónapra vagy napra szűrünk. Így az időpontokra készített index is segíthet.";
    protected override string Preconditions => "Igazolt beépített timestamp oszlop, YYYY / YYYY-MM / YYYY-MM-DD formátum és pontos szöveges egyenlőség szükséges. Az év 0001 és 4712 közötti. Az időszámítás előtti megfelelő időszakot is megtartjuk. Egyéni formátum, időzóna, külön szöveg-összehasonlítási szabály és negált feltétel nem támogatott.";
    // A to_char(infinity) NULL, a véges tartomány feltétele viszont hamis. Ezek pozitív
    // szűrésként egyenértékűek, NOT alatt azonban nem; a tagadott részfákat nem járjuk be.
    protected override bool IncludeNegatedPredicates => false;

    /// <summary>A rögzített dátumszöveghez külön Kr. u. és Kr. e. intervallumot készít, ha az adott nap létezik.</summary>
    protected override Node? Rewrite(Node predicate)
    {
        if (RewriteAst.Op(predicate.AExpr) != "=")
            return null;
        var left = predicate.AExpr.Lexpr;
        var right = predicate.AExpr.Rexpr;
        if (right?.FuncCall is not null)
            (left, right) = (right, left);
        if (left?.FuncCall is not { } function || RewriteAst.GetFunctionName(function) != "to_char" || function.Args.Count != 2 ||
            function.Over is not null || function.AggFilter is not null || function.AggDistinct || function.AggOrder.Count != 0 || function.AggStar || function.AggWithinGroup ||
            !RewriteAst.IsColumnReference(function.Args[0]) || !RewriteAst.Text(function.Args[1], out var format) || !RewriteAst.Text(right, out var value))
            return null;
        int precision = format switch { "YYYY" => 1, "YYYY-MM" => 2, "YYYY-MM-DD" => 3, _ => 0 };
        if (precision == 0 || value.Length != precision * 3 + 1 ||
            value.Where((_, i) => i != 4 && i != 7).Any(c => c is < '0' or > '9') ||
            precision > 1 && value[4] != '-' || precision > 2 && value[7] != '-')
            return null;
        int year = int.Parse(value.AsSpan(0, 4), CultureInfo.InvariantCulture);
        int month = precision > 1 ? int.Parse(value.AsSpan(5, 2), CultureInfo.InvariantCulture) : 1;
        int day = precision > 2 ? int.Parse(value.AsSpan(8, 2), CultureInfo.InvariantCulture) : 1;
        // A PostgreSQL első, csak részben ábrázolható évét kihagyjuk. Az SQL dátumbevitelében nincs nulladik év.
        if (year is < 1 or > 4712 || month is < 1 or > 12 || day < 1)
            return null;

        string column = function.Args[0].Deparse().GetValueOrThrow();
        var ranges = new List<string>();
        if (day <= DateTime.DaysInMonth(year, month))
        {
            var start = new DateOnly(year, month, day);
            var end = precision switch { 1 => start.AddYears(1), 2 => start.AddMonths(1), _ => start.AddDays(1) };
            ranges.Add(Range(column, start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }
        if (day <= DaysInBcMonth(year, month))
        {
            int endYear = year, endMonth = month, endDay = day;
            if (precision == 1) { endYear--; endMonth = 1; endDay = 1; }
            else if (precision == 2 || ++endDay > DaysInBcMonth(year, month))
            {
                endDay = 1;
                if (++endMonth > 12) { endMonth = 1; endYear--; }
            }
            string start = FormattableString.Invariant($"{year:0000}-{month:00}-{day:00} BC");
            string end = endYear == 0 ? "0001-01-01" : FormattableString.Invariant($"{endYear:0000}-{endMonth:00}-{endDay:00} BC");
            ranges.Add(Range(column, start, end));
        }
        return ranges.Count == 0 ? null : PgAst.Expression(string.Join(" OR ", ranges.Select(range => "(" + range + ")")));
    }

    private static string Range(string column, string start, string end)
        => $"{column} >= TIMESTAMP '{start}' AND {column} < TIMESTAMP '{end}'";

    /// <summary>A Kr. e. naptári hónap hosszát a PostgreSQL évszámozásához igazított szökőévből számolja.</summary>
    private static int DaysInBcMonth(int year, int month)
    {
        // Az SQL szerinti Kr. e. 1. a csillagászati nulladik év; szökőnapja eltér a Kr. u. 1. évétől.
        int astronomicalYear = 1 - year;
        bool leap = astronomicalYear % 4 == 0 && (astronomicalYear % 100 != 0 || astronomicalYear % 400 == 0);
        return month == 2 ? (leap ? 29 : 28) : month is 4 or 6 or 9 or 11 ? 30 : 31;
    }
}
