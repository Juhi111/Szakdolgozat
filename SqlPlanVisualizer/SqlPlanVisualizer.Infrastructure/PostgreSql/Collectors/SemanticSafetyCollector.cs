using System.Globalization;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

/// <summary>Lehetséges jelentésbeli csapdákra figyelmeztet; a felhasználó szándékát nem találgatja átírással.</summary>
public sealed class SemanticSafetyCollector : ISqlAstCollector
{
    /// <summary>A csomópont fajtája szerint a megfelelő jelentésbeli ellenőrzéseket futtatja, és SemanticObservations elemeket gyűjt.</summary>
    public void Collect(NodeVisit entry, SqlStatementSummary summary)
    {
        if (entry.Node is A_Expr e && new AstContextResolver().GetClause(entry) is AstClause.Where or AstClause.JoinOn)
            Between(e, summary);
        if (entry.Node is A_Expr division && IntegerDivisionPattern.Matches(division))
        {
            bool known = IntegerDivisionPattern.IsInteger(division.Lexpr) && IntegerDivisionPattern.IsInteger(division.Rexpr);
            summary.SemanticObservations.Add(new("INTEGER_DIVISION", known ? "Az egészosztás elhagyja a törtrészt" : "Ellenőrizd az osztás operandusainak típusát",
                known ? "Mindkét operandus egész típusú: az osztás nullához közelítve csonkol, például 3 / 10 eredménye 0." :
                "Ha mindkét operandus egész típusú, az osztás elhagyja a törtrészt. Az oszlopok típusát ebből az SQL-ből nem igazoltuk.",
                "Arány vagy százalék számításánál ellenőrizd, kell-e törtrész. Ha igen, az osztás előtt alakíts legalább egy operandust numeric típusra; az eredmény utólagos castja nem hozza vissza az elveszett részt. Nem módosítjuk automatikusan.",
                division.Location >= 0 ? division.Location : null));
        }
        if (entry.Node is FuncCall function) Aggregate(function, summary);
        if (entry.Node is not SelectStmt select)
            return;
        DistinctOn(select, summary);
        LeftJoin(select, summary);
        CountAfterLeftJoin(select, summary);
    }

    /// <summary>Jelzi, amikor a bal csoportban a pár nélküli sort a COUNT(*) is megszámolhatja.</summary>
    private static void CountAfterLeftJoin(SelectStmt select, SqlStatementSummary summary)
    {
        if (!LeftJoinFilterPattern.TryReadJoin(select, out var join) || select.WhereClause is not null || select.HavingClause is not null ||
            select.GroupClause.Count == 0) return;
        var left = join.Larg.RangeVar;
        string qualifier = left.Alias?.Aliasname ?? left.Relname;
        if (!select.GroupClause.All(n => n.ColumnRef is { Fields.Count: 2 } c && c.Fields[0].String?.Sval == qualifier && c.Fields[1].String is not null)) return;
        foreach (var target in select.TargetList)
        {
            if (target.ResTarget?.Val?.FuncCall is not { AggDistinct: false, AggFilter: null, Over: null, AggOrder.Count: 0 } f ||
                RewriteAst.GetFunctionName(f) != "count" || !(f.AggStar || f.Args.Count == 1 && RewriteAst.Integer(f.Args[0], out _))) continue;
            summary.SemanticObservations.Add(new("COUNT_AFTER_LEFT_JOIN", "A COUNT a pár nélküli bal oldali sort is számolja",
                "A LEFT JOIN jobb oldali találat nélkül is megtartja a bal oldali sort. A COUNT(*) vagy nem NULL konstans számlálása ezért nem feltétlenül a jobb oldali találatok számát adja; egy ilyen sornál 0 helyett 1 lehet az eredmény.",
                "Ha a jobb oldali találatokat számolnád, annak egy igazoltan nem NULL azonosítóját számold. Ellenőrizd a szándékot és a kapcsolás többszörözését; az eredményt megváltoztató cserét nem végezzük automatikusan.", f.Location >= 0 ? f.Location : null));
        }
    }

    /// <summary>A mindig nem NULL CASE számlálását és a sorrend nélküli tömb/szöveg összesítést külön jelzi.</summary>
    private static void Aggregate(FuncCall function, SqlStatementSummary summary)
    {
        string name = RewriteAst.GetFunctionName(function);
        int? offset = function.Location >= 0 ? function.Location : null;
        if (name == "count" && !function.AggDistinct && function.Args.Count == 1 && function.Args[0].CaseExpr is { Args.Count: > 0 } c &&
            c.Defresult?.AConst is { Isnull: false } && c.Args.All(n => n.CaseWhen?.Result?.AConst is { Isnull: false }))
            summary.SemanticObservations.Add(new("COUNT_CASE_NON_NULL", "A COUNT a CASE mindkét eredményét megszámolja",
                "A CASE minden ága nem NULL állandót ad. A COUNT ezért az összesítésbe jutó minden sort megszámolja, a 0 értékű eredményeket is.",
                "Ha csak a feltételnek megfelelő sorokat szeretnéd számolni, COUNT(*) FILTER (WHERE feltétel) lehet megfelelő. Előbb ellenőrizd a szándékot; ezt nem írjuk át automatikusan.", offset));
        if (name is "array_agg" or "string_agg" && function.AggOrder.Count == 0 && function.Over is null)
            summary.SemanticObservations.Add(new("UNORDERED_AGGREGATE", "Az összesített elemek sorrendje nincs helyben megadva",
                $"A(z) {name} hívás nem tartalmaz saját ORDER BY részt. A bemenet sorrendje befolyásolja az elkészült tömb vagy szöveg elemeinek sorrendjét.",
                "Ha számít a sorrend, az aggregátumon belül add meg a kívánt rendezést és szükség esetén az egyedi tie-breaker kulcsot. A külső ORDER BY az eredménysorokat rendezi; a kívánt belső sorrendet nem találgatjuk.", offset));
    }

    /// <summary>ISO dátum felső határánál elmagyarázza az éjfélhatárt, az ismeretlen oszloptípust feltételesen kezelve.</summary>
    private static void Between(A_Expr e, SqlStatementSummary summary)
    {
        // Csak szokásos BETWEEN és ISO-formátumú napra pontos határok használhatók; az oszlop nevéből nem következtetünk a típusára.
        if (e.Kind != A_Expr_Kind.AexprBetween || e.Rexpr?.List?.Items.Count != 2)
            return;
        var left = e.Lexpr;
        if (left is null)
            return;
        bool knownTimestamp = left.TypeCast is { } cast &&
            (RewriteAst.Type(cast.TypeName, "timestamp") || RewriteAst.Type(cast.TypeName, "timestamptz"));
        if (!RewriteAst.IsColumnReference(left) && !(knownTimestamp && RewriteAst.IsColumnReference(left.TypeCast.Arg)))
            return;
        var upper = e.Rexpr.List.Items[1];
        if (upper.TypeCast is { } typed)
        {
            if (!(RewriteAst.Type(typed.TypeName, "date") || RewriteAst.Type(typed.TypeName, "timestamp") || RewriteAst.Type(typed.TypeName, "timestamptz")))
                return;
            upper = typed.Arg;
        }
        if (!RewriteAst.Text(upper, out var text) || !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return;
        string column = (knownTimestamp ? left.TypeCast.Arg : left).Deparse().GetValueOrThrow();
        string next = date < DateOnly.MaxValue ? date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "a következő nap";
        summary.SemanticObservations.Add(new("TIMESTAMP_BETWEEN_BOUNDARY", "A dátumos felső határ nem feltétlenül a teljes napot jelenti",
            $"{column} BETWEEN … AND '{text}': a BETWEEN mindkét határt beleérti. " +
            (knownTimestamp ? "Az időbélyeggé alakított értéknél" : "Ha az oszlop timestamp vagy timestamptz típusú, akkor") +
            $" a felső határ {text} 00:00:00; például az aznapi 12:00 már kimarad. " +
            (knownTimestamp ? "" : "Az oszlop típusa ebből az SQL-ből nem igazolt; date típusnál a teljes dátum belefér."),
            $"Ellenőrizd, teljes napot vagy pontos időpontot akartál-e megadni. Teljes zárónaphoz a következő nap előtti feltétel lehet megfelelő: < '{next}'. " +
            "Ez megváltoztatja az eredményt, ezért nem írjuk át automatikusan. Időzónás értéknél a naptári napot a kívánt időzónában határozd meg; nem feltétlenül 24 óra.",
            e.Location >= 0 ? e.Location : null));
    }

    /// <summary>Ha nincs csoporton belüli döntő rendezési kulcs, jelzi a nem meghatározott sorválasztást.</summary>
    private static void DistinctOn(SelectStmt select, SqlStatementSummary summary)
    {
        if (select.DistinctClause.Count == 0 || select.DistinctClause.Any(n => n.ColumnRef is null))
            return;
        // Ha a kimenet csak csoportosító oszlopokat tartalmaz, a kiválasztott reprezentáns nem különböztethető meg.
        if (select.TargetList.All(t => t.ResTarget?.Val is { } value && select.DistinctClause.Any(d => RewriteAst.SameColumn(d, value))))
            return;
        if (select.SortClause.Any(s => s.SortBy?.Node is not { } value || !select.DistinctClause.Any(d => RewriteAst.SameColumn(d, value))))
            return;
        string keys = string.Join(", ", select.DistinctClause.Select(node => node.Deparse().GetValueOrThrow()));
        summary.SemanticObservations.Add(new("DISTINCT_ON_NO_TIEBREAKER", "A DISTINCT ON nem mondja meg, melyik csoportbeli sort válassza",
            $"DISTINCT ON ({keys}): " + (select.SortClause.Count == 0 ? "nincs ORDER BY." : "az ORDER BY csak a csoportot meghatározó oszlopokat rendezi.") +
            " Ha egy csoportban több, eltérő kimenetű sor van, a választás nem meghatározott. Az egyediséget ez az SQL-vizsgálat nem igazolja.",
            "Add meg a kívánt sorrendet a csoportosító oszlopok után, például időpont DESC, majd egyedi azonosító. A megfelelő sorrend üzleti döntés; egy már eleve egyedi csoportnál nincs sorválasztási probléma. A kiegészítés eredményt változtathat, ezért nem automatikus.",
            select.DistinctClause[0].ColumnRef.Location >= 0 ? select.DistinctClause[0].ColumnRef.Location : null));
    }

    /// <summary>A jobb oldali NULL-okat kizáró WHERE feltételnél a lehetséges szándékbeli eltérésre figyelmeztet.</summary>
    private static void LeftJoin(SelectStmt select, SqlStatementSummary summary)
    {
        foreach (var (column, e) in LeftJoinFilterPattern.Read(select))
        {
            summary.SemanticObservations.Add(new("LEFT_JOIN_NULL_REJECTING_FILTER", "A WHERE kizárhatja a pár nélküli bal oldali sorokat",
                $"A LEFT JOIN jobb oldalára hivatkozó {column.Deparse().GetValueOrThrow()} oszlopot összehasonlító feltétel a WHERE-ben szerepel. " +
                "A szokásos beépített összehasonlításoknál a hiányzó jobb oldali sor NULL értéke nem teljesíti ezt a feltételt: a bal oldali sor így kiesik.",
                "Ha csak párral rendelkező sorokat keresel, ez szándékos lehet. Ha a pár nélküli sorokat is meg akarod tartani, vizsgáld meg a feltétel ON részbe helyezését. Ez más eredményt adhat; nem mozgatjuk automatikusan. Egyéni operátor esetén annak NULL-kezelését is ellenőrizni kell.",
                e.Location >= 0 ? e.Location : null));
        }
    }
}
