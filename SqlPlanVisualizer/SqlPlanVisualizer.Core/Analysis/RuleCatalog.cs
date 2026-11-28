namespace SqlPlanVisualizer.Core.Analysis;

public enum RuleCategory { PerformanceOpportunity, QuerySemantics, Information }
public sealed record RuleDescriptor(string RuleId, RuleCategory Category, string Detection, string Suppression,
    string RewriteConditions, string PlanEvidence, string DocumentationUrl);

/// <summary>Az új szabálycsomag ellenőrizhető szerződései. A régi szabályok leírása fokozatosan migrálható ide.</summary>
public static class RuleCatalog
{
    public static IReadOnlyList<RuleDescriptor> Entries { get; } = Array.AsReadOnly(new RuleDescriptor[]
    {
        new("DATE_TRUNC_IN_PREDICATE", RuleCategory.PerformanceOpportunity,
            "Beépített nevű date_trunc közvetlen oszlopon, WHERE/ON feltételben.", "Kimeneti kifejezés vagy egyéni sémájú függvény nem jelzés.",
            "DATE_TRUNC_RANGE_REWRITE; más szűrés csak megfigyelés.", "A felismerés önmagában nem igazol indexvesztést.", "https://www.postgresql.org/docs/18/functions-datetime.html"),
        new("DATE_TRUNC_RANGE_REWRITE", RuleCategory.PerformanceOpportunity,
            "Nap/hónap/év egyenlőség pontos időszakkezdettel, típusos ISO literállal.", "Eltolt határ, tartományon kívüli év, extra argumentum, nem egyenlőség: nincs átírás.",
            "Igazolt pg_catalog.timestamp oszlop; ismeretlen, domain, date és timestamptz típusnál futtatás tiltva.", "A gyorsulást csak külön mérés igazolhatja.", "https://www.postgresql.org/docs/18/functions-datetime.html"),
        new("CORRELATED_SCALAR_SUBQUERY", RuleCategory.PerformanceOpportunity,
            "Felső szintű SELECT közvetlen skalár kimenete, egyértelmű minősített külső hivatkozással.", "Árnyékolt alias, CTE, mélyebb alkérdés vagy nem feloldható scope kimarad.",
            "Nincs automatikus JOIN-átírás; sor-, NULL- és hibaszemantika megőrzése szükséges.", "REPEATED_SUBPLAN tényleges loops és inkluzív idő.", "https://www.postgresql.org/docs/18/sql-expressions.html"),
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
