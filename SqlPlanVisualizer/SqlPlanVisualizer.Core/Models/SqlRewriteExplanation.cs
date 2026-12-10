using SqlPlanVisualizer.Core.Knowledge;

namespace SqlPlanVisualizer.Core.Models;

/// <summary>Az átírás közérthető bemutatása; nem helyettesíti a végrehajtás előtti ellenőrzéseket.</summary>
public sealed record SqlRewriteExplanation(string RuleId, string Title, string Change, string Reason,
    string BeforeSql, string AfterSql, string UserCheck, string? ArticleId, int OccurrenceCount = 1)
{
    public string DisplayTitle => OccurrenceCount > 1 ? $"{Title} · {OccurrenceCount} helyen" : Title;
    public bool HasExample => !string.IsNullOrWhiteSpace(BeforeSql) && !string.IsNullOrWhiteSpace(AfterSql);
    public bool HasUserCheck => !string.IsNullOrWhiteSpace(UserCheck);
    public bool HasArticle => ArticleId is not null;
}

public static class SqlRewriteExplanations
{
    private sealed record Text(string Change, string Reason, string UserCheck = "");
    private static readonly IReadOnlyDictionary<string, Text> Explanations = new Dictionary<string, Text>(StringComparer.Ordinal)
    {
        ["ARITHMETIC_EQUALITY_REWRITE"] = new(
            "A számítást az érték oldalára tettük, így közvetlenül az oszlopot hasonlítjuk össze.",
            "Az index az oszlop eredeti értékei szerint rendezett. Az amount + 5 feltételhez ez a sorrend nem használható olyan közvetlenül, mint az amount = 15 kereséshez. Az átrendezés ezért segíthet megtalálni a megfelelő sorokat a teljes tábla átnézése helyett.",
            "Nagyon nagy számoknál és kerekített értékeknél az eredeti számítás külön figyelmet igényel."),
        ["COUNT_EXISTENCE_REWRITE"] = new(
            "A találatok megszámolása helyett azt kérdezzük, van-e legalább egy.",
            "Ha csak az igen vagy nem válasz kell, felesleges az összes találatot megszámolni. Az EXISTS már az első megfelelő sornál választ adhat. Sok kapcsolódó sor esetén így kevesebb munka maradhat az adatbázisnak."),
        ["LIKE_LITERAL_REWRITE"] = new(
            "A pontos szöveges egyezést egyszerű összehasonlítással írjuk le.",
            "A LIKE általában mintát keres. Itt nincs változó szövegrészt jelölő % vagy _, ezért valójában egy konkrét értéket keresünk. Az egyenlőség ezt világosabban fejezi ki; ettől a lekérdezés terve akár változatlan is maradhat.",
            "A kis- és nagybetűk, illetve az ékezetek kezelése maradjon ugyanaz."),
        ["BOOLEAN_CASE_REWRITE"] = new(
            "Az igen/nem értékből képzett szám helyett közvetlenül a feltételt vizsgáljuk.",
            "A CASE először 1-re vagy 0-ra alakítja az értéket, majd ezt a számot hasonlítja össze. A közvetlen logikai feltétel ugyanezt rövidebben mondja el. Az IS TRUE alak a hiányzó értéket is külön kezeli."),
        ["DATE_CAST_RANGE_REWRITE"] = new(
            "A dátummá alakítás helyett a keresett nap elejét és végét adjuk meg.",
            "A korábbi feltétel minden vizsgált időpontból levágja az időrészt. A tartományos feltételnél az oszlop értéke változatlan marad, ezért az időpontokra készített index rögtön a megfelelő naphoz vezetheti a keresést. A következő nap kezdete már nem tartozik bele.",
            "Paraméterként véges dátumot használj, amelyhez még hozzáadható egy nap; az infinity különértékeket ez a változat nem kezeli. Időzónás adatoknál a helyi nap határait is ellenőrizd."),
        ["YEAR_RANGE_REWRITE"] = new(
            "Az évszám kiszámítása helyett az év eleje és a következő év eleje között keresünk.",
            "A dátumok időrendben szerepelnek az indexben. Két időhatár megadásával az adatbázis egy összefüggő részt kereshet meg, ahelyett hogy minden vizsgált dátumból külön kiolvasná az évet.",
            "Időzónás adatoknál az évhatárt is ugyanabban az időzónában kell értelmezni."),
        ["DATE_TRUNC_RANGE_REWRITE"] = new(
            "Az időpontok kerekítése helyett közvetlenül a keresett időszakra szűrünk.",
            "A date_trunc például minden időpontot a hónap első napjára alakít. Ha inkább a hónap kezdetét és a következő hónap kezdetét adjuk meg, az eredeti időpontokra készített index is segíthet. Így a keresésnek nem kell minden vizsgált értéket előbb átalakítania.",
            "Ezt az átírást a program csak időzónát nem tároló időpontoknál engedi futtatni."),
        ["TO_CHAR_DATE_RANGE_REWRITE"] = new(
            "A dátum szöveggé alakítása helyett a keresett év, hónap vagy nap határaival szűrünk.",
            "A to_char minden vizsgált időpontból szöveget készít. A közvetlen időhatárokhoz az időpontokra készített index is használható lehet. A formátumból hiányzó időszámítás-jelölés miatt az azonos szöveget adó régi dátumokat is megtartjuk.",
            "Csak a YYYY, YYYY-MM és YYYY-MM-DD formátumot, pontos egyezést és időzóna nélküli időpontokat támogatjuk."),
        ["HAVING_GROUP_KEY_REWRITE"] = new(
            "A sorok szűrését a csoportosítás elé tettük.",
            "Ha például csak bizonyos ügyfelek kellenek, a többi ügyfél sorait már az összesítés előtt el lehet hagyni. Így kevesebb adat kerülhet a csoportosításba. A PostgreSQL ezt magától is felismerheti, ezért a terv nem minden esetben változik."),
        ["OR_TO_IN_REWRITE"] = new(
            "Az ugyanarra az oszlopra írt vagy-feltételeket egy IN-listába vontuk össze.",
            "Az értéklista egy helyen mutatja meg, mely értékeket fogadjuk el. Könnyebb átnézni és bővíteni, mint az ismétlődő összehasonlításokat. Ez főleg olvashatósági javítás; az adatbázis mindkét alakot ugyanúgy is végrehajthatja."),
        ["SINGLETON_IN_REWRITE"] = new(
            "Az egyetlen értéket tartalmazó IN-listát egyszerű összehasonlításra cseréltük.",
            "Ha csak egy elfogadott érték van, nincs szükség felsorolásra. A feltétel rövidebb és közvetlenebb lesz. Ez önmagában általában nem jelent érezhető gyorsulást."),
        ["DUPLICATE_IN_REWRITE"] = new(
            "A többször felsorolt értékekből csak egyet hagytunk meg.",
            "Ugyanannak az értéknek a megismétlése nem ad új találatot: az IN-lista nem többszörözi meg az eredménysorokat. A rövidebb felsorolás könnyebben ellenőrizhető; a fő előnye itt is az egyszerűbb SQL."),
        ["NOT_IN_EXISTS_REWRITE"] = new(
            "Közvetlenül azt vizsgáljuk, hogy nincs-e kapcsolódó sor.",
            "A NOT EXISTS a hiányzó kapcsolat keresését írja le: például azokat az ügyfeleket választja ki, akiknek nincs rendelésük. Az adatbázis ehhez célzott kapcsolási tervet választhat. A program előbb ellenőrzi, hogy hiányzó érték miatt nem változna-e meg a feltétel jelentése."),
        ["LEFT_JOIN_ANTI_REWRITE"] = new(
            "Az összekapcsolás és az üres találat vizsgálata helyett a kapcsolat hiányát keressük.",
            "Ha a jobb oldali táblából nem kellenek adatok, csak azt szeretnénk tudni, hogy nincs benne pár, a NOT EXISTS pontosabban fejezi ki a célt. Nem szükséges ehhez összekapcsolt eredménysorokat előállítani."),
        ["REDUNDANT_DISTINCT_REWRITE"] = new(
            "Elhagytuk a DISTINCT-et, mert az ellenőrzött kulcsok már biztosítják az egyedi sorokat.",
            "A DISTINCT az ismétlések eltávolításához rendezést vagy külön nyilvántartást kérhet az adatbázistól. Ha a kimenet eleve egyedi, ez a munka felesleges. A program az adatbázis kulcsai alapján ellenőrzi, hogy valóban nincs szükség rá."),
        ["DISTINCT_JOIN_EXISTS_REWRITE"] = new(
            "A kapcsolás és az utólagos ismétlésszűrés helyett csak a kapcsolat létezését vizsgáljuk.",
            "Egy ügyfél több rendelése a JOIN után több azonos ügyfélsort is létrehozhat, amelyeket a DISTINCT később eltüntet. Az EXISTS csak azt kérdezi, van-e rendelés. Így nem kell előbb létrehozni, majd kiszűrni ezeket az ismétléseket."),
        ["DISTINCT_ROW_NUMBER_REWRITE"] = new(
            "Az ismétlődő sorok közül sorszámozással tartunk meg egyet.",
            "A változat az azonos kimeneti értékű sorokat csoportba teszi, megszámozza őket, majd minden csoport első sorát választja. Ez más feladatokra bonthatja az ismétlések eltávolítását. Külön kipróbálható megoldás, mert a sorszámozás és a köztes eredmény előállítása több munkát is jelenthet.",
            "Ezt a változatot érdemes külön mérni: a sorszámozás lassabb is lehet."),
        ["EXPERIMENTAL_DISTINCT_REWRITE"] = new(
            "Elhagyjuk az ismétlődő sorok eltávolítását.",
            "Az adatbázisnak így nem kell a teljes eredményt egyediség szerint rendeznie vagy nyilvántartania. Ez akkor használható, ha a feladat megengedi az ismétlődő sorokat, vagy az eredmény más okból már egyedi.",
            "Ugyanaz a sor többször is megjelenhet. Csak akkor válaszd, ha ez megfelel a feladatnak."),
        ["EXPERIMENTAL_CASE_REWRITE"] = new(
            "A szöveg kis- vagy nagybetűssé alakítása nélkül keresünk.",
            "A LOWER vagy UPPER minden vizsgált szöveget átalakít. Elhagyásával az eredeti oszlopra készített index közvetlenebbül használható lehet. A keresés viszont más találatokat adhat, ha a betűméret számít.",
            "Az Anna és anna eltérően viselkedhet a keresésben. Nézd meg, melyik egyezésre van szükséged."),
        ["EXPERIMENTAL_PREFIX_REWRITE"] = new(
            "A szöveg belseje helyett csak a megadott kezdettel keresünk.",
            "A kezdő % miatt az adatbázis bárhol keresheti a szövegrészletet. Enélkül ismertté válik a keresett szó eleje, ami megfelelő indexszel szűkebb keresést tehet lehetővé.",
            "A '%alma%' megtalálja a vadalma szót is, az 'alma%' már nem. Csak akkor válaszd, ha a szöveg elején szeretnél keresni."),
        ["EXPERIMENTAL_COLUMNS_REWRITE"] = new(
            "Az összes oszlop helyett csak a kiválasztott oszlopokat kérjük le.",
            "Kevesebb oszlop esetén kevesebb adatot kell továbbítani és a későbbi műveletekben kezelni. Ha minden szükséges adat benne van egy indexben, akár a táblasorok egy része is kihagyható az olvasásból.",
            "A kihagyott oszlopok eltűnnek az eredményből. DISTINCT mellett a sorok száma is változhat.")
    };

    public static IReadOnlyList<SqlRewriteExplanation> Describe(SqlRewriteSuggestion suggestion) => Collect(suggestion)
        .GroupBy(step => step.RuleId, StringComparer.Ordinal)
        .Select(group => group.First() with { OccurrenceCount = group.Sum(step => step.OccurrenceCount) }).ToArray();

    private static IReadOnlyList<SqlRewriteExplanation> Collect(SqlRewriteSuggestion suggestion)
    {
        if (suggestion.IsExperimental)
        {
            var result = suggestion.ExperimentalBase is { } baseline ? Collect(baseline).ToList() : [];
            result.AddRange(suggestion.ExperimentalChoices.Distinct().Select(choice => DescribeRule(OptionalRuleId(choice), suggestion)));
            return result.Count > 0 ? result.AsReadOnly() : [DescribeRule(suggestion.RuleId, suggestion)];
        }
        if (suggestion.AppliedSteps.Count > 0)
            return suggestion.AppliedSteps.SelectMany(Collect).ToArray();
        return [DescribeRule(suggestion.RuleId, suggestion)];
    }

    public static string Brief(SqlRewriteSuggestion suggestion) => suggestion.IsExperimental
        ? "Külön kipróbálható változat a kiválasztott módosításokkal. Az eredmény is megváltozhat."
        : suggestion.AppliedSteps.Count > 0 ? $"{Describe(suggestion).Sum(step => step.OccurrenceCount)} módosítást végeztünk. A lépések okát és példáit a Részletek fülön találod."
        : Explanations.TryGetValue(suggestion.RuleId, out var text) ? text.Change : suggestion.Explanation;

    public static string Checks(SqlRewriteSuggestion suggestion) => string.Join("\n", Describe(suggestion)
        .Select(step => step.UserCheck).Where(text => !string.IsNullOrWhiteSpace(text)).Distinct());

    private static string OptionalRuleId(string choice) => "EXPERIMENTAL_" + choice.ToUpperInvariant() + "_REWRITE";
    private static SqlRewriteExplanation DescribeRule(string ruleId, SqlRewriteSuggestion fallback)
    {
        var article = SqlKnowledgeCatalog.ForRule(ruleId);
        bool known = Explanations.TryGetValue(ruleId, out var text);
        return new(ruleId, article?.Title ?? fallback.Title, known ? text!.Change : fallback.Explanation,
            known ? text!.Reason : "Ehhez a változathoz még nincs külön részletes magyarázat.", article?.BeforeSql ?? "", article?.AfterSql ?? "",
            known ? text!.UserCheck : "", article?.Id);
    }
}
