namespace SqlPlanVisualizer.Core.Analysis;

public enum RuleCategory
{
    PerformanceOpportunity, QuerySemantics, Information
}
public sealed record RuleDescriptor(string RuleId, RuleCategory Category, string Detection, string Suppression,
    string RewriteConditions, string PlanEvidence, string DocumentationUrl);

/// <summary>Az új szabálycsomag ellenőrizhető szerződései. A régi szabályok leírása fokozatosan migrálható ide.</summary>
public static partial class RuleCatalog
{
    public static IReadOnlyList<RuleDescriptor> Entries
    {
        get;
    } = Array.AsReadOnly(new RuleDescriptor[]
    {
        new("AGGREGATE_FILTER_REWRITE", RuleCategory.PerformanceOpportunity,
            "A NULL-t eredményező CASE helyett az összesítés FILTER feltételt kap.", "Csak egy WHEN ág, hiányzó vagy NULL ELSE ág, közvetlen oszlop vagy egész konstans, támogatott beépített aggregátum. ELSE 0 és ablakfüggvény nem cserélhető.",
            "Támogatott AST-alak, beépített műveletek szokásos jelentésével.", "Külön eredményellenőrzés és ismételt mérés szükséges; a szabály nem ígér gyorsulást.", "https://www.postgresql.org/docs/18/sql-expressions.html#SYNTAX-AGGREGATES"),
        new("REDUNDANT_GROUP_BY_REWRITE", RuleCategory.PerformanceOpportunity,
            "A teljes elsődleges kulcs mellett a tábla többi csoportosító oszlopa elhagyható.", "Egy közvetlen tábla igazolt, nem halasztható elsődleges kulcsa szükséges, összetett kulcsnál minden oszlop. GROUPING SETS, GROUPING és sorszámhivatkozás nem támogatott.",
            "Friss kulcs- és típusmetaadatból futás előtt újrageneráljuk.", "Külön eredményellenőrzés és ismételt mérés szükséges; a szabály nem ígér gyorsulást.", "https://www.postgresql.org/docs/18/sql-select.html#SQL-GROUPBY"),
        new("INNER_ORDER_BY_REWRITE", RuleCategory.PerformanceOpportunity,
            "A sorrendet nem használó létezésvizsgálat vagy külső összesítés belső rendezését elhagyjuk.", "Csak EXISTS, illetve közvetlen külső COUNT/MIN/MAX esetén. LIMIT, OFFSET, DISTINCT, ablakfüggvény és belső függvényhívás mellett megtartjuk.",
            "Támogatott AST-alak, beépített műveletek szokásos jelentésével.", "Külön eredményellenőrzés és ismételt mérés szükséges; a szabály nem ígér gyorsulást.", "https://www.postgresql.org/docs/18/functions-subquery.html#FUNCTIONS-SUBQUERY-EXISTS"),
        new("DISJOINT_UNION_ALL_REWRITE", RuleCategory.PerformanceOpportunity,
            "A kulcs és a két eltérő szűrőfeltétel igazolja, hogy az ismétlődések szűrése fölösleges.", "Azonos tábla azonos oszlopai, teljes elsődleges kulcs a kimenetben; ugyanarra a kimeneti egész oszlopra két különböző egész konstanssal szűrünk. Tetszőleges UNION nem cserélhető.",
            "Friss kulcs- és típusmetaadatból futás előtt újrageneráljuk.", "Külön eredményellenőrzés és ismételt mérés szükséges; a szabály nem ígér gyorsulást.", "https://www.postgresql.org/docs/18/queries-union.html"),
        new("CTE_INLINING_REWRITE", RuleCategory.PerformanceOpportunity,
            "A NOT MATERIALIZED engedi a CTE és a felhasználó lekérdezés közös optimalizálását.", "PostgreSQL 12+. Nem rekurzív SELECT, függvényhívás, cast, LIMIT, DISTINCT és ablakfüggvény nélkül. Többszöri hivatkozásnál lassabb is lehet.",
            "Támogatott AST-alak, beépített műveletek szokásos jelentésével.", "Külön eredményellenőrzés és ismételt mérés szükséges; a szabály nem ígér gyorsulást.", "https://www.postgresql.org/docs/18/queries-with.html#QUERIES-WITH-CTE-MATERIALIZATION"),
        new("PREAGGREGATE_JOIN_REWRITE", RuleCategory.PerformanceOpportunity,
            "A jobb oldali sorokat kulcsonként összesítjük, majd az egyedi bal oldali sorhoz kapcsoljuk.", "Külön mérhető alternatíva. Egyszerű INNER JOIN, teljes bal elsődleges kulcs a kapcsolásban és a csoportosításban, közvetlen numerikus aggregátumok. Külső kapcsolás, szűrés és lebegőpontos összegzés nem támogatott.",
            "Friss kulcs- és típusmetaadatból futás előtt újrageneráljuk.", "Külön eredményellenőrzés és ismételt mérés szükséges; a szabály nem ígér gyorsulást.", "https://www.postgresql.org/docs/18/queries-table-expressions.html#QUERIES-GROUP"),
        new("SCALAR_AGGREGATE_JOIN_REWRITE", RuleCategory.PerformanceOpportunity,
            "Az azonos kapcsolású skalár összesítéseket egyszer csoportosítjuk, majd LEFT JOIN-nal kapcsoljuk vissza.", "Külön mérhető alternatíva. Egy közvetlen külső tábla; közvetlen, numerikus összesítő alkérdések egyenlőségkapcsolattal. A hiányzó COUNT érték bigint típusú 0, más összesítés NULL marad.",
            "Friss kulcs- és típusmetaadatból futás előtt újrageneráljuk.", "Külön eredményellenőrzés és ismételt mérés szükséges; a szabály nem ígér gyorsulást.", "https://www.postgresql.org/docs/18/functions-aggregate.html"),
        new("DISTINCT_USAGE", RuleCategory.Information,
            "Sima SELECT DISTINCT; az ismétlődő eredménysorok eltávolítása.", "A DISTINCT ON külön szabályhoz tartozik. A jelenlét önmagában nem hiba.",
            "Elhagyás csak igazolt egyediség vagy külön választott alternatíva esetén; JOIN mellett egy táblakulcs önmagában nem elég.", "A kulcsadat és a mért terv pontosíthatja a vizsgálatot; nem ígérünk gyorsulást.", "https://www.postgresql.org/docs/18/sql-select.html"),
        new("LIMIT_WITHOUT_ORDER", RuleCategory.Information,
            "Felső szintű SELECT pozitív egész LIMIT-tel, ORDER BY nélkül.", "Belső SELECT, köztük EXISTS-ben lévő LIMIT, nem ad találatot. Ha bármelyik sor megfelel, nem szükséges módosítás.",
            "Nincs automatikus rendezés: a kívánt sorrend üzleti döntés.", "Az eredmény kiszámíthatóságára hívja fel a figyelmet, nem teljesítményhibát állapít meg.", "https://www.postgresql.org/docs/18/queries-limit.html"),
        new("TIMESTAMP_BETWEEN_BOUNDARY", RuleCategory.QuerySemantics,
            "WHERE/ON közönséges BETWEEN, közvetlen oszlop vagy explicit időbélyeg-cast, ISO dátumos felső határ.", "Explicit date/bármely más bal oldali cast, kifejezés, NOT BETWEEN, dinamikus vagy időpontot tartalmazó felső határ kimarad. Az ismeretlen oszloptípus feltételes szöveget kap.",
            "Csak megfigyelés: a következő nap kizáró felső határa eredményt változtat.", "Nincs tervből igazolt típus vagy szándék.", "https://www.postgresql.org/docs/18/functions-comparison.html"),
        new("LEFT_JOIN_NULL_REJECTING_FILTER", RuleCategory.QuerySemantics,
            "Két közvetlen táblás LEFT JOIN; WHERE felső szintű AND-tagjában minősített jobb oldali oszlop és nem NULL literál összehasonlítása.", "OR/NOT, USING/NATURAL, összetett JOIN, aliasárnyékolás, CTE, nem minősített oszlop kimarad.",
            "Nincs automatikus ON-áthelyezés: megváltoztatja az eredményt. Egyéni operátor NULL-viselkedése külön vizsgálandó.", "AST-megfigyelés, nem lassulási bizonyíték.", "https://www.postgresql.org/docs/18/queries-table-expressions.html"),
        new("DISTINCT_ON_NO_TIEBREAKER", RuleCategory.QuerySemantics,
            "Oszlopos DISTINCT ON további kimenettel; ORDER BY hiányzik vagy csak a csoportosító oszlopokat rendezi.", "Sima DISTINCT, kifejezéses DISTINCT ON, csak csoportosító oszlopokat kiíró kimenet és további rendezési kifejezés kimarad.",
            "Nincs automatikus rendezés: a kívánt sor üzleti döntés; egyedi csoportnál nincs probléma.", "Nem bizonyítjuk az adatok ismétlődését vagy a csoportkulcs egyediségét.", "https://www.postgresql.org/docs/18/queries-select-lists.html"),
        new("CTE_LATE_FILTER", RuleCategory.PerformanceOpportunity,
            "CTE Scan névvel és Filterrel; a konfigurált eldobásszám és arány teljesül.", "Becsült terv, hiányzó/hibás mérés, nulla loops és küszöb alatti eldobás kimarad.",
            "A CTE_INLINING_REWRITE külön mérhető alternatíva lehet; a tervjelzés önmagában nem elég hozzá. PostgreSQL 12+ szükséges.", "Rows Removed by Filter × loops, eldobási arány; nem állítjuk, hogy explicit MATERIALIZED szerepelt.", "https://www.postgresql.org/docs/18/queries-with.html"),
        new("TRIGRAM_SEARCH_CANDIDATE", RuleCategory.PerformanceOpportunity,
            "Egy közvetlen táblás SELECT WHERE-jében közvetlen oszlop LIKE/ILIKE kezdő helyettesítő karakteres literállal; indexoperátorosztály és extension metaadat.", "Allekérdezés, CTE, kifejezéses bal oldal, NOT LIKE, ESCAPE, paraméter és nem kezdő helyettesítő karakter kimarad.",
            "Csak magyarázat. Nincs automatikus indexlétrehozás vagy jelentésváltoztató SQL-átírás.", "Használható GIN/GiST index, pg_trgm tulajdonú operátorosztály és tervbeli név; részleges index illeszkedése nem igazolt.", "https://www.postgresql.org/docs/18/pgtrgm.html"),
        new("DATE_TRUNC_IN_PREDICATE", RuleCategory.PerformanceOpportunity,
            "Beépített nevű date_trunc közvetlen oszlopon, WHERE/ON feltételben.", "Kimeneti kifejezés vagy egyéni sémájú függvény nem jelzés.",
            "DATE_TRUNC_RANGE_REWRITE; más szűrés csak megfigyelés.", "A felismerés önmagában nem igazol indexvesztést.", "https://www.postgresql.org/docs/18/functions-datetime.html"),
        new("DATE_TRUNC_RANGE_REWRITE", RuleCategory.PerformanceOpportunity,
            "Másodperc/perc/óra/nap/hét/hónap/negyedév/év összehasonlítása típusos vagy típus nélküli ISO literállal, illetve ismert date/timestamp paraméterrel; =, <>, <, <=, >, >= operátor.", "A literál pontos időszakkezdő legyen. Paraméternél más érték esetén az eredeti feltétel marad. Kétértelmű dátumszöveg, időzónás literál, extra argumentum vagy egyéni függvény kimarad.",
            "Igazolt pg_catalog.timestamp oszlop; ismeretlen, domain, date és timestamptz típusnál futtatás tiltva.", "A gyorsulást csak külön mérés igazolhatja.", "https://www.postgresql.org/docs/18/functions-datetime.html"),
        new("TO_CHAR_DATE_RANGE_REWRITE", RuleCategory.PerformanceOpportunity,
            "to_char közvetlen oszlopon, YYYY / YYYY-MM / YYYY-MM-DD formátummal, pontos szöveges egyenlőségben.", "NOT alatti feltétel, explicit kolláció, más formátum/operátor, dinamikus határ vagy 0001–4712 tartományon kívüli év kimarad.",
            "Igazolt pg_catalog.timestamp szükséges; az AD és BC időszakokat külön, a saját naptári határaikkal őrizzük meg.", "Az index használatát a terv, a gyorsulást külön mérés mutatja meg.", "https://www.postgresql.org/docs/18/functions-formatting.html"),
        new("CORRELATED_SCALAR_SUBQUERY", RuleCategory.PerformanceOpportunity,
            "Felső szintű SELECT közvetlen skalár kimenete, egyértelmű minősített külső hivatkozással.", "Árnyékolt alias, CTE, mélyebb alkérdés vagy nem feloldható scope kimarad.",
            "A SCALAR_AGGREGATE_JOIN_REWRITE szűk, metaadattal igazolt esetekre külön alternatívát ad; más skalár alkérdést nem cserélünk.", "REPEATED_SUBPLAN tényleges loops és inkluzív idő.", "https://www.postgresql.org/docs/18/sql-expressions.html"),
        new("REPEATED_SUBPLAN", RuleCategory.PerformanceOpportunity,
            "Parent Relationship = SubPlan; legalább 100 loops és 10 ms inkluzív idő × loops.", "InitPlan, hiányzó/hibás mérés, 0 loops, kis munkamennyiség kimarad.",
            "Nincs automatikus átírás.", "Actual Loops, Actual Total Time; a szorzat nem kizárólagos falióra-idő.", "https://www.postgresql.org/docs/18/using-explain.html"),
        new("CORRELATED_SCALAR_WITH_REPEATED_SUBPLAN", RuleCategory.PerformanceOpportunity,
            "A gyökér Output listájának azonos pozíciója pontos SubPlan-névre hivatkozik; egyetlen megfelelő tervtalálat.", "Hiányzó VERBOSE Output, eltérő elemszám, összetett kifejezés vagy kétértelmű név esetén nincs összekötés.",
            "Nincs automatikus átírás.", "Kimeneti pozíció és Subplan Name, nem pusztán hasonló táblanév.", "https://www.postgresql.org/docs/18/using-explain.html"),
        new("HIGH_JOIN_FILTER_REMOVAL", RuleCategory.PerformanceOpportunity,
            "Join művelet Rows Removed by Join Filter × loops értéke eléri a konfigurált eldobási küszöböt (alapérték 10000).", "Hiányzó, nem véges, negatív adat, 0 loops vagy kis eldobásszám kimarad.",
            "Nincs automatikus feltételmozgatás, különösen külső JOIN esetén.", "Az elvetett sorpárok száma, nem a JOIN hibájának vagy feltételtípusának bizonyítéka.", "https://www.postgresql.org/docs/18/using-explain.html"),
        new("HIGH_INDEX_RECHECK_REMOVAL", RuleCategory.PerformanceOpportunity,
            "Index/bitmap olvasás Rows Removed by Index Recheck × loops értéke eléri az eldobási küszöböt.", "Pusztán Recheck Cond jelenléte, hiányzó mérés vagy kis eldobásszám nem jelzés.",
            "Nincs automatikus index- vagy work_mem módosítás.", "A lossy blokkok és az index típusa kiegészítő bizonyíték; worker adatokat nem számolunk kétszer.", "https://www.postgresql.org/docs/18/using-explain.html"),
        new("FOREIGN_KEY_INDEX_CANDIDATE", RuleCategory.PerformanceOpportunity,
            "Normál, leszármazott nélküli táblán FK; nincs az összes FK-oszlopot kezdő kulcsként lefedő teljes, használható, alapértelmezett B-tree index.", "Meglévő megfelelő összetett index elnyomja a jelzést; ismeretlen relációhatókör kimarad.",
            "Csak idézett DDL-minta, soha nem automatikus végrehajtás.", "Ismételt táblabejárás erősítheti a vizsgálat indokát, de nem bizonyítja az okot.", "https://www.postgresql.org/docs/18/ddl-constraints.html"),
        new("HIGH_PLANNING_SHARE", RuleCategory.PerformanceOpportunity,
            "Legalább 10 ms tervezés és legalább 25% a planning + execution összegéből.", "Hiányzó/hibás idő, becsült terv, nulla végrehajtási idő vagy rövid tervezés kimarad.",
            "Nincs automatikus PREPARE/paraméterezés.", "Planning Time külön van az Execution Time-tól; nem teljes kliensoldali késleltetés.", "https://www.postgresql.org/docs/18/sql-explain.html"),
        new("HIGH_JIT_SHARE", RuleCategory.PerformanceOpportunity,
            "Soros terv: legalább 10 ms JIT és legalább 20% az execution időből.", "Párhuzamos terv, hiányzó JIT Timing, hibás idő és executionnél nagyobb JIT kimarad.",
            "Csak kontrollált összehasonlítás javasolt, nincs automatikus SET.", "Felső szintű JIT Timing Total; része a végrehajtásnak, nem adandó hozzá.", "https://www.postgresql.org/docs/18/jit-decision.html")
    });
    public static RuleDescriptor? Find(string ruleId) => Entries.FirstOrDefault(r => r.RuleId == ruleId);
}
