using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Analysis;

namespace SqlPlanVisualizer.Core.Models;

/// <summary>Az átírás közérthető bemutatása; nem helyettesíti a végrehajtás előtti ellenőrzéseket.</summary>
public sealed record SqlRewriteExplanation(string RuleId, string Title, string Change, string Reason,
    string BeforeSql, string AfterSql, string UserCheck, string? ArticleId, int OccurrenceCount = 1)
{
    public string DisplayTitle => OccurrenceCount > 1 ? $"{Title} · {OccurrenceCount} helyen" : Title;
    public bool HasExample => !string.IsNullOrWhiteSpace(BeforeSql) && !string.IsNullOrWhiteSpace(AfterSql);
    public bool HasUserCheck => !string.IsNullOrWhiteSpace(UserCheck);
    public bool HasArticle => ArticleId is not null;
    public string ClassificationLabel => RuleCatalog.Classify(RuleId) is { } rule ? $"{rule.FamilyName} · {rule.ApplicationName}" : "";
}

public static class SqlRewriteExplanations
{
    private sealed record Text(string Change, string Reason, string UserCheck = "");
    private static readonly IReadOnlyDictionary<string, Text> Explanations = new Dictionary<string, Text>(StringComparer.Ordinal)
    {
        ["ARITHMETIC_EQUALITY_REWRITE"] = new(
            "A számítást az érték oldalára tettük, így közvetlenül az oszlopot hasonlítjuk össze.",
            "Az index az oszlop eredeti értékei szerint rendezett. Az amount + 5 feltételhez ez a sorrend nem használható olyan közvetlenül, mint az amount = 15 kereséshez. Az átrendezés ezért segíthet megtalálni a megfelelő sorokat a teljes tábla átnézése helyett."),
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
            "A korábbi feltétel minden vizsgált időpontból levágja az időrészt. A tartományos feltételnél az oszlop értéke változatlan marad, ezért az időpontokra készített index rögtön a megfelelő naphoz vezetheti a keresést. A következő nap kezdete már nem tartozik bele."),
        ["YEAR_RANGE_REWRITE"] = new(
            "Az évszám kiszámítása helyett az év eleje és a következő év eleje között keresünk.",
            "A dátumok időrendben szerepelnek az indexben. Két időhatár megadásával az adatbázis egy összefüggő részt kereshet meg, ahelyett hogy minden vizsgált dátumból külön kiolvasná az évet."),
        ["DATE_TRUNC_RANGE_REWRITE"] = new(
            "Az időpontok kerekítése helyett közvetlenül a keresett időszakra szűrünk.",
            "A date_trunc például minden időpontot a hónap első napjára alakít. Ha inkább a hónap kezdetét és a következő hónap kezdetét adjuk meg, az eredeti időpontokra készített index is segíthet. Így a keresésnek nem kell minden vizsgált értéket előbb átalakítania."),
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
        ["AGGREGATE_FILTER_REWRITE"] = new("A NULL-t eredményező CASE helyett az összesítés FILTER feltételt kap.", "Csak egy WHEN ág, hiányzó vagy NULL ELSE ág, közvetlen oszlop vagy egész konstans, támogatott beépített aggregátum. ELSE 0 és ablakfüggvény nem cserélhető."),
        ["REDUNDANT_GROUP_BY_REWRITE"] = new("A teljes elsődleges kulcs mellett a tábla többi csoportosító oszlopa elhagyható.", "Egy közvetlen tábla igazolt, nem halasztható elsődleges kulcsa szükséges, összetett kulcsnál minden oszlop. GROUPING SETS, GROUPING és sorszámhivatkozás nem támogatott."),
        ["INNER_ORDER_BY_REWRITE"] = new("A sorrendet nem használó külső összesítés belső rendezését elhagyjuk.", "Közvetlen külső COUNT/MIN/MAX esetén. Az EXISTS saját egyszerűsítő szabályt kapott. LIMIT, OFFSET, DISTINCT, ablakfüggvény és belső függvényhívás mellett megtartjuk."),
        ["DISJOINT_UNION_ALL_REWRITE"] = new("A kulcs és a két eltérő szűrőfeltétel igazolja, hogy az ismétlődések szűrése fölösleges.", "Azonos tábla azonos oszlopai, teljes elsődleges kulcs a kimenetben; ugyanarra a kimeneti egész oszlopra két különböző egész konstanssal szűrünk. Tetszőleges UNION nem cserélhető."),
        ["CTE_INLINING_REWRITE"] = new("A NOT MATERIALIZED engedi a CTE és a felhasználó lekérdezés közös optimalizálását.", "PostgreSQL 12+. Nem rekurzív SELECT, függvényhívás, cast, LIMIT, DISTINCT és ablakfüggvény nélkül. Többszöri hivatkozásnál lassabb is lehet."),
        ["PREAGGREGATE_JOIN_REWRITE"] = new("A jobb oldali sorokat kulcsonként összesítjük, majd az egyedi bal oldali sorhoz kapcsoljuk.", "Külön mérhető alternatíva. Egyszerű INNER JOIN, teljes bal elsődleges kulcs a kapcsolásban és a csoportosításban, közvetlen numerikus aggregátumok. Külső kapcsolás, szűrés és lebegőpontos összegzés nem támogatott."),
        ["SCALAR_AGGREGATE_JOIN_REWRITE"] = new("Az azonos kapcsolású skalár összesítéseket egyszer csoportosítjuk, majd LEFT JOIN-nal kapcsoljuk vissza.", "Külön mérhető alternatíva. Egy közvetlen külső tábla; közvetlen, numerikus összesítő alkérdések egyenlőségkapcsolattal. A hiányzó COUNT érték bigint típusú 0, más összesítés NULL marad."),
        ["COALESCE_FILTER_REWRITE"] = new("A NULL-helyettesítés nélkül is ugyanazok a sorok jutnak át a szűrésen.", "Egy közvetlen tábla igazolt egész vagy numeric oszlopa; két egész konstans, pozitív WHERE/AND-környezet. A helyettesítő érték nem teljesítheti az összehasonlítást. NOT és OR belsejét nem cseréljük."),
        ["GROUPED_DISTINCT_REWRITE"] = new("A csoportok már különböző sorokat adnak, ezért a DISTINCT elhagyható.", "Minden közvetlen csoportkulcs azonos alakban szerepeljen a kimenetben. Csak oszlopos kimenet és támogatott beépített aggregátum; GROUPING SETS, ablak és sorokat többszöröző függvény kizárva."),
        ["EXISTS_SIMPLIFICATION_REWRITE"] = new("A létezésvizsgálathoz nem kell egyediséget szűrni, sorokat rendezni vagy egyetlen találatra korlátozni.", "Egyszerű SELECT kimenete SELECT 1-re cserélhető; a pozitív konstans LIMIT elhagyható. Aggregátum, OFFSET, DISTINCT ON, halmazművelet, ablak, függvényhívás és további alkérdés kizárva."),
        ["MERGE_IN_REWRITE"] = new("AND esetén a közös, OR esetén az összes felsorolt értékből készítünk egy IN-listát.", "Azonos igazolt egész vagy numeric oszlop és NULL nélküli egész konstanslisták. Közvetlen WHERE/AND-metszet vagy WHERE-ben, illetve AND-tagként szereplő OR-unió. NOT alá nem lépünk; csak az üres AND-metszet lesz FALSE."),
        ["LEFT_JOIN_INNER_REWRITE"] = new("A WHERE kizárja a pár nélküli sorokat, így a LEFT JOIN helyett INNER JOIN használható.", "Két igazolt tábla, támogatott kulcsegyenlőségek és beépített típusú jobb oszlop közvetlen WHERE-összehasonlítása. A WHERE a helyén marad. OR, NULL-t elfogadó feltétel és függvényhívás kizárva."),
        ["AND_TO_NOT_IN_REWRITE"] = new("Az azonos oszlop értékeit kizáró AND-feltételeket egyetlen NOT IN-listával írjuk le.", "Csak közvetlen oszlop és azonos fajtájú, nem NULL egész vagy szövegkonstansok. Beépített összehasonlítást feltételezünk; függvény, cast és változó érték nem támogatott."),
        ["DUPLICATE_ORDER_BY_REWRITE"] = new("Az ORDER BY-ban ismétlődő oszlop első előfordulását megtartjuk, a későbbi ismétlést elhagyjuk.", "Csak azonos alakú közvetlen oszlophivatkozás. Kifejezés, sorszám, explicit COLLATE és USING operátor nem része az összevonásnak."),
        ["COUNT_CONSTANT_REWRITE"] = new("A nem NULL egész konstans minden bemeneti sornál számít, ezért a COUNT(*) világosabban fejezi ki a célt.", "Csak közvetlen egész konstans beépített COUNT hívásban. DISTINCT, NULL, cast és aggregátumon belüli ORDER BY nem támogatott. A FILTER és OVER változatlan."),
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

    /// <summary>Az átírási láncot szabályonként összevonja a megjelenítéshez, az előfordulások számát megtartva.</summary>
    public static IReadOnlyList<SqlRewriteExplanation> Describe(SqlRewriteSuggestion suggestion) => Collect(suggestion)
        .GroupBy(step => step.RuleId, StringComparer.Ordinal)
        .Select(group => group.First() with { OccurrenceCount = group.Sum(step => step.OccurrenceCount) }).ToArray();

    /// <summary>Kibontja az összevont és kísérleti javaslatok lépéseit; a kísérlet automatikus előzménye sem vész el.</summary>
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

    /// <summary>A kártyához rövid összegzést választ; az automatikus és kísérleti változatot külön nevezi meg.</summary>
    public static string Brief(SqlRewriteSuggestion suggestion) => suggestion.IsExperimental
        ? "Külön kipróbálható változat a kiválasztott módosításokkal. Az eredmény is megváltozhat."
        : suggestion.AppliedSteps.Count > 0 ? $"{Describe(suggestion).Sum(step => step.OccurrenceCount)} módosítást végeztünk. A lépések okát és példáit a Részletek fülön találod."
        : Explanations.TryGetValue(suggestion.RuleId, out var text) ? text.Change : suggestion.Explanation;

    /// <summary>Az egyes lépések felhasználói ellenőrzéseit ismétlődés nélkül összefűzi.</summary>
    public static string Checks(SqlRewriteSuggestion suggestion) => string.Join("\n", Describe(suggestion)
        .Select(step => step.UserCheck).Where(text => !string.IsNullOrWhiteSpace(text)).Distinct());

    private static string OptionalRuleId(string choice) => "EXPERIMENTAL_" + choice.ToUpperInvariant() + "_REWRITE";
    /// <summary>A szabályhoz tudástári címet és példát rendel; ismeretlen szabálynál a javaslat saját magyarázatát használja.</summary>
    private static SqlRewriteExplanation DescribeRule(string ruleId, SqlRewriteSuggestion fallback)
    {
        var article = SqlKnowledgeCatalog.ForRule(ruleId);
        bool known = Explanations.TryGetValue(ruleId, out var text);
        return new(ruleId, article?.Title ?? fallback.Title, known ? text!.Change : fallback.Explanation,
            known ? text!.Reason : "Ehhez a változathoz még nincs külön részletes magyarázat.", article?.BeforeSql ?? "", article?.AfterSql ?? "",
            known ? text!.UserCheck : "", article?.Id);
    }
}
