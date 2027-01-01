using SqlPlanVisualizer.Core.Analysis;

namespace SqlPlanVisualizer.Core.Knowledge;

public sealed record SqlKnowledgeArticle(string Id, string Title, string Category, string Explanation, string Caution,
    string BeforeSql = "", string AfterSql = "", string[]? Rules = null, string? DetailedArticleId = null)
{
    public IReadOnlyList<string> RuleIds { get; } = Array.AsReadOnly(Rules ?? []);
    public IEnumerable<RuleClassification> RuleClassifications => RuleIds.Select(RuleCatalog.Classify).OfType<RuleClassification>();
    public string RuleClassificationSummary => string.Join(" · ", RuleClassifications.Select(r => $"{r.FamilyName} / {r.ApplicationName}").Distinct());
    public string RuleOfflineSummary => string.Join("\n", RuleClassifications.Select(r => r.OfflineDescription).Distinct());
    public bool HasRuleClassification => RuleClassifications.Any();

    public IReadOnlyList<KnowledgeSection> Sections { get; init; } = [];
}

/// <summary>Offline tudástár rövid bevezetőkkel, témakörökkel és külön részletes magyarázatokkal.</summary>
public static class SqlKnowledgeCatalog
{
    public const string Basics = "SQL alapfogalmak";
    public const string Rewrites = "Átírási szabályok";
    public const string SqlObservations = "SQL megfigyelések";
    public const string ExplainNodes = "EXPLAIN műveletek";
    public const string ExplainObservations = "EXPLAIN megfigyelések";
    public static IReadOnlyList<string> Categories { get; } = Array.AsReadOnly(new[] { Basics, Rewrites, SqlObservations, ExplainNodes, ExplainObservations });
    public static IReadOnlyList<SqlKnowledgeArticle> Articles { get; } = Build();
    public static SqlKnowledgeArticle? Find(string? id) => Articles.FirstOrDefault(a => a.Id == id);
    public static SqlKnowledgeArticle? ForRule(string? id) => Articles.FirstOrDefault(a => a.RuleIds.Contains(id, StringComparer.Ordinal));
    /// <summary>Minden keresőszót megkövetel, ékezet- és kisbetűfüggetlenül a cikk teljes kereshető szövegében.</summary>
    public static IEnumerable<SqlKnowledgeArticle> Search(string? text)
    {
        var words = KnowledgeSearch.Fold(text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return Articles;
        return Articles.Where(a =>
        {
            string searchable = KnowledgeSearch.Fold($"{a.Title} {a.Category} {a.Explanation} {a.Caution} {a.BeforeSql} {a.AfterSql} {string.Join(" ", a.RuleIds)} {a.RuleClassificationSummary} {string.Join(" ", a.Sections.Select(section => section.Title + " " + section.Text))}");
            return words.All(word => searchable.Contains(word, StringComparison.Ordinal));
        });
    }
    /// <summary>Egy közös katalógusba rendezi az alapfogalmakat, átírásokat, tervműveleteket és megfigyeléseket.</summary>
    private static IReadOnlyList<SqlKnowledgeArticle> Build()
    {
        var items = new List<SqlKnowledgeArticle>();
        items.AddRange(SqlDatabaseBasicsArticles.Articles);
        items.AddRange(SqlExplainNodeArticles.All);
        void Concept(string id, string title, string explanation, string caution = "") => items.Add(new(id, title, Basics, explanation, caution) { Sections = SqlBasicKnowledgeSections.For(id) });
        void Rewrite(string id, string title, string explanation, string caution, string before = "", string after = "") =>
            items.Add(new("rewrite-" + id.ToLowerInvariant(), title, Rewrites, explanation, caution, before, after, [id]) { Sections = SqlRewriteKnowledgeSections.For(id) });

        Concept("select", "SELECT és eredménysorok", "A SELECT adatokat kérdez le. A FROM adja a forrást, a WHERE szűri a sorokat, a kimeneti lista pedig meghatározza a visszaadott oszlopokat.", "A SELECT függvényt is hívhat, ezért a szöveg eleje önmagában nem bizonyítja, hogy mellékhatásmentes.");
        Concept("predicate", "Szűrési feltétel (predikátum)", "Igaz, hamis vagy ismeretlen értékre kiértékelhető kifejezés. A WHERE csak az igaz eredményű sorokat tartja meg; a [NULL](concept:null) miatti ismeretleneket nem.");
        Concept("index", "Index", "A tábla mellett fenntartott keresési szerkezet. Megfelelő feltételnél kevesebb adat beolvasásával találhatók meg a sorok. Gyakori változata a [B-fa index](concept:btree).", "Az index helyet foglal és az adatváltoztatásoknál is karban kell tartani. Megléte nem garantál gyorsulást.");
        Concept("btree", "B-fa (B-tree) index", "Rendezett kulcsokat tároló, kiegyensúlyozott faszerkezet. Egyenlőségnél vagy tartománykeresésnél a megfelelő kulcsokhoz lehet jutni a teljes tábla bejárása helyett.", "A keresésnek illeszkednie kell az index kulcsához, típusához és rendezési szabályaihoz. Sok találatnál a teljes tábla beolvasása is kedvezőbb lehet.");
        Concept("sargable", "Indexszel jól kereshető feltétel", "Ha az indexelt oszlop közvetlenül hasonlítható egy értékhez vagy tartományhoz, a [B-fa](concept:btree) hatékonyan szűkítheti a keresést. Az oszlopra tett függvény ezt az egyszerű keresést megakadályozhatja.", "A függvény nem tilt minden indexhasználatot: a kifejezéshez illő [kifejezésindex](concept:expression-index) külön lehetőség.");
        Concept("expression-index", "Kifejezésindex", "Nem az eredeti oszlopra, hanem egy kifejezés eredményére készülő [index](concept:index), például lower(name). Az ugyanilyen kifejezésre szűrő lekérdezést segítheti.", "Nem tetszőleges függvény indexelhető; az indexelt kifejezésnek a PostgreSQL változatlansági feltételeit is teljesítenie kell.");
        Concept("null", "NULL és háromértékű logika", "A NULL hiányzó vagy ismeretlen érték. A NULL = NULL eredménye sem igaz, hanem ismeretlen. Hiányzó értéket IS NULL vagy IS NOT NULL feltétellel vizsgálunk.", "Átíráskor a NULL kezelését is meg kell őrizni; a NOT IN és a NOT EXISTS általában nem felcserélhető.");
        Concept("types", "Adattípus és CAST", "Az adattípus mondja meg, hogy egy oszlop számot, szöveget vagy például időpontot tárol. A CAST más alakra vált: az időpontból például csak a napot tartja meg.", "Az átalakítás kerekíthet, levághat részleteket, vagy hibát jelezhet, ha az érték nem fér el az új típusban.");
        Concept("number-limits", "Számábrázolás és túlcsordulás", "Egyes számfajták csak adott határok között tárolnak értékeket. Az int32 például egy 32 bites egész szám: legfeljebb 2 147 483 647 fér bele. Ha egy művelet ennél nagyobb eredményt adna, az adatbázis hibát jelez; ezt hívják túlcsordulásnak.", "A tizedes törteket közelítő számfajták kerekíthetnek is. Ezért egy papíron helyes átrendezésnél az [adattípust](concept:types) is figyelembe kell venni.");
        Concept("range", "Félig nyílt időintervallum", "A kezdő időpontot megtartjuk, a következő időszak kezdetét kizárjuk: ts >= kezdet AND ts < vég. Így nem kell a nap utolsó lehetséges törtrészét megadni.", "Időzónás adatoknál az is számít, melyik helyi idő szerint értjük a nap kezdetét. Mindkét lekérdezésnél ugyanazt használd.");
        Concept("exists", "EXISTS és NOT EXISTS", "Az EXISTS azt vizsgálja, van-e legalább egy megfelelő sor; a NOT EXISTS ennek hiányát. Nem kell a találatok teljes darabszámát előállítani.", "A létezésvizsgálat hamarabb befejeződhet. Mellékhatásos vagy hibát okozó kifejezéseknél a kiértékelés megváltozása is számít.");
        Concept("join", "JOIN és a sorok többszöröződése", "A JOIN kapcsolási feltétel alapján párosít sorokat. Ha egy bal oldali sorhoz három jobb oldali sor illik, abból három eredménysor keletkezhet.", "Ha csak a kapcsolat létezése kell, az [EXISTS](concept:exists) gyakran pontosabban fejezi ki a szándékot. A cseréhez a kívánt eredményt is ismerni kell.");
        Concept("distinct", "DISTINCT és egyediség", "A DISTINCT az összes kijelölt oszlop együttes értéke alapján távolítja el az ismétlődő sorokat. Ehhez rendezés vagy hash alapú feldolgozás is szükséges lehet.", "Csak bizonyított egyediség esetén hagyható el. A [JOIN](concept:join) egy egyedi bemeneti sort is többszörözhet.");
        Concept("keys", "Elsődleges és egyedi kulcs", "A PRIMARY KEY egyedileg azonosítja a sort és nem enged NULL-t. A UNIQUE szintén egyediséget ír elő, de a NULL szabályai eltérhetnek.", "Egy átírás csak a ténylegesen ellenőrzött kulcsokra és oszloptulajdonságokra támaszkodhat.");
        Concept("grouping", "GROUP BY, WHERE és HAVING", "A WHERE a csoportosítás bemeneti sorait szűri, a GROUP BY csoportokat képez, a HAVING pedig a csoportok közül választ. Az összesítő függvények például darabszámot vagy összeget adnak.", "Csoportosító kulcs feltétele néha korábbra vihető. A COUNT(*) > 5 típusú csoportfeltétel viszont nem egyszerű sorszűrés.");
        Concept("window", "Ablakfüggvény és ROW_NUMBER", "Az ablakfüggvény a kapcsolódó sorokat is vizsgálja, miközben megtartja a sorokat. A ROW_NUMBER a PARTITION BY szerinti csoportokon belül sorszámoz.", "A sorszámozás rendezést és további munkát igényelhet. ORDER BY nélkül nincs általános ígéret arra, melyik különböző sor lesz az első.");
        Concept("cte", "CTE és materializálás", "A WITH névvel hivatkozható részlekérdezést ad. Materializáláskor köztes eredmény készül, amelyet a későbbi műveletek olvasnak.", "Ez elkerülhet ismételt számítást, de memória- vagy lemezmunkát is okozhat, és korlátozhatja a feltételek korábbi alkalmazását.");
        Concept("collation", "Kolláció", "A szövegek összehasonlításának és rendezésének szabályrendszere. Meghatározhatja például, hogyan számítanak az ékezetek vagy a kis- és nagybetűk.", "Két szöveges művelet eredményazonosságát az adattípus és a kolláció együtt befolyásolja.");
        Concept("plan", "Végrehajtási terv", "A PostgreSQL által választott műveletsor: például beolvasás, szűrés, kapcsolás és rendezés. A tervező becslésekkel hasonlítja össze a lehetőségeket.", "A becsült költség nem milliszekundum. A kedvezőbbnek tűnő SQL nem feltétlenül kap más vagy gyorsabb tervet.");
        Concept("benchmark", "Mérés és eredményazonosság", "A változatok futási idejét összehasonlítható körülmények között, több mintával érdemes mérni. Ettől külön kérdés, hogy ugyanazokat az eredménysorokat adják-e.", "Az EXPLAIN ANALYZE végrehajtja a lekérdezést. A gyorsítótár, terhelés és paraméterek befolyásolják a mérést; egy eredmény nem általános gyorsulási garancia.");

        Rewrite("ARITHMETIC_EQUALITY_REWRITE", "Számítás áthelyezése az oszlopról", "Az összeadást vagy kivonást a konstans oldalára visszük. Az oszlop így közvetlenül kereshető lehet az [indexben](concept:index), például egy [B-fában](concept:btree).", "Az összeadást és kivonást a program támogatott számfajtáknál írja át. Nagyon nagy számok és kerekített értékek külön figyelmet igényelnek; erről a [számábrázolásnál](concept:number-limits) olvashatsz.", "amount + 5 = 20", "amount = 15");
        Rewrite("COUNT_EXISTENCE_REWRITE", "Darabszám helyett létezésvizsgálat", "Ha csak az számít, van-e találat, az [EXISTS](concept:exists) ezt közvetlenül fejezi ki, és az első megfelelő sornál leállhat.", "COUNT(*) vagy minősített belső oszlopot számoló COUNT összehasonlítására érvényes; csoportosítás, korlátozás és mellékhatásos kifejezés nem kezelhető automatikusan.", "(SELECT COUNT(*) FROM orders o WHERE o.customer_id = c.id) > 0", "EXISTS (SELECT 1 FROM orders o WHERE o.customer_id = c.id)");
        Rewrite("LIKE_LITERAL_REWRITE", "Mintakeresés helyett egyenlőség", "Aktív % és _ nélkül a LIKE teljes szöveges értéket keres. Az egyenlőség egyszerűbben jelzi ezt a szándékot.", "A kis- és nagybetűk, valamint az ékezetek [összehasonlítása](concept:collation) maradjon ugyanaz. A program csak a támogatott szöveges eseteket írja át; gyorsulás nem garantált.", "name LIKE 'Anna'", "name = 'Anna'");
        Rewrite("BOOLEAN_CASE_REWRITE", "CASE helyett logikai vizsgálat", "A logikai oszlopból 1/0 értéket képző CASE közvetlen feltétellel helyettesíthető. Az IS TRUE és IS NOT TRUE a [NULL](concept:null) helyes kezelését is kifejezi.", "Csak a támogatott egyfeltételes 1/0 vagy 0/1 CASE alakokra alkalmazzuk.", "CASE WHEN active THEN 1 ELSE 0 END = 1", "active IS TRUE");
        Rewrite("DATE_CAST_RANGE_REWRITE", "Dátummá alakítás helyett napi tartomány", "A napi keresést [időintervallummal](concept:range) adjuk meg. Nem kell minden oszlopértéken CAST-ot végezni, így megfelelő [B-fa index](concept:btree) is segíthet.", "Időzónás adatoknál ugyanazt a helyi napot kell érteni az eredeti és az új feltétel alatt. A program az oszlop [adattípusát](concept:types) is ellenőrzi. Ismert date paraméterrel és BETWEEN feltétellel is működik; a zárónap teljes egészében beletartozik. Paraméterrel is közvetlen határokat írunk, például created_at >= p_day AND created_at < p_day + 1. Ehhez véges dátumot várunk, amelynek van következő napja; az infinity különértékek nem támogatottak.", "created_at::date = DATE '2026-01-15'", "created_at >= DATE '2026-01-15' AND created_at < DATE '2026-01-16'");
        Rewrite("YEAR_RANGE_REWRITE", "Évkinyerés helyett éves tartomány", "Az évszám kiszámítása helyett az év eleje és a következő év eleje között keresünk. Az [indexszel jól kereshető feltétel](concept:sargable) kevesebb beolvasást tehet lehetővé.", "Időzónás adatoknál az évhatárt is ugyanabban az időzónában kell értelmezni. Ismert egész paramétert, például p_year-t is támogatunk. A paraméter neve a rutinban megmarad; a közvetlen éves tartomány támogatott bemenete az 1–9998 közötti év vagy NULL.", "EXTRACT(YEAR FROM created_at) = 2026", "created_at >= DATE '2026-01-01' AND created_at < DATE '2027-01-01'");
        Rewrite("DATE_TRUNC_RANGE_REWRITE", "Dátumcsonkolás helyett időszakhatárok", "A date_trunc eredményének vizsgálata helyett közvetlen [időtartományra](concept:range) szűrünk; a nyers oszlopra készített [index](concept:index) így használhatóbb lehet.", "A megadott dátumnak valóban az időszak elejére kell esnie. Ezt a változatot a program csak időzónát nem tároló időpontoknál engedi futtatni. Ismert dátumparaméternél is ellenőrzi az időszakkezdést; eltérő értéknél megtartja az eredeti feltételt.", "date_trunc('month', created_at) = TIMESTAMP '2026-01-01 00:00:00'", "created_at >= TIMESTAMP '2026-01-01 00:00:00' AND created_at < TIMESTAMP '2026-02-01 00:00:00'");
        Rewrite("TO_CHAR_DATE_RANGE_REWRITE", "Dátumformázás helyett időszakhatárok", "A to_char szöveget készít az időpontból. A YYYY, YYYY-MM vagy YYYY-MM-DD pontos egyezését közvetlen [időtartománnyal](concept:range) írjuk le, így az időpontokra épített [index](concept:index) is segíthet. Mivel ezek a formátumok nem jelzik az időszámítást, a megfelelő időszámítás előtti dátumoknak is külön tartományt hagyunk.", "Csak igazolt, időzóna nélküli időpontokat támogatunk, 0001 és 4712 közötti évvel. Egyéni formátum, negált feltétel és eltérő szöveg-összehasonlítás esetén nincs automatikus átírás. A gyorsulást méréssel ellenőrizd.", "to_char(created_at, 'YYYY-MM') = '2026-01'", "(created_at >= TIMESTAMP '2026-01-01' AND created_at < TIMESTAMP '2026-02-01') OR (created_at >= TIMESTAMP '2026-01-01 BC' AND created_at < TIMESTAMP '2026-02-01 BC')");
        Rewrite("HAVING_GROUP_KEY_REWRITE", "Csoportkulcs szűrése a WHERE részben", "A csoportosító oszlop feltétele már a [GROUP BY](concept:grouping) előtt szűkítheti a feldolgozandó sorokat.", "Összesített érték feltételét nem visszük át. A PostgreSQL ugyanezt már optimalizálhatta, ezért a [terv](concept:plan) akár változatlan maradhat.", "GROUP BY customer_id HAVING customer_id > 100", "WHERE customer_id > 100 GROUP BY customer_id");
        Rewrite("OR_TO_IN_REWRITE", "Egyenlőséglánc helyett IN", "Az azonos oszlopot értékekhez hasonlító OR-láncot egy felsorolással fejezzük ki. Rövidebb és könnyebben olvasható lesz.", "Ez elsősorban olvashatósági változás. A tervező gyakran azonos tervet készít.", "status = 'new' OR status = 'paid'", "status IN ('new', 'paid')");
        Rewrite("SINGLETON_IN_REWRITE", "Egyetlen IN-érték egyszerűsítése", "Egyetlen elemmel a felsorolás közvetlen összehasonlítással fejezhető ki. A [hiányzó értékek](concept:null) kezelése is megmarad.", "Az egyszerűbb írásmód önmagában nem jelent kisebb futási időt.", "status IN ('paid')", "status = 'paid'");
        Rewrite("DUPLICATE_IN_REWRITE", "Ismétlődő értékek eltávolítása", "Az azonos felsorolt érték nem ad új találatot. Az ismétlések elhagyásával az IN-lista áttekinthetőbb lesz.", "Csak azonos, közvetlenül megadott értékeket vonunk össze. Számítások és függvényhívások eredményét nem találgatjuk.", "id IN (1, 2, 1)", "id IN (1, 2)");
        Rewrite("NOT_IN_EXISTS_REWRITE", "NOT IN helyett NOT EXISTS", "A hiányzó kapcsolat keresését közvetlen [NOT EXISTS](concept:exists) feltétellel fejezzük ki.", "Mindkét összehasonlított oszlopnál ki kell zárni a hiányzó, [NULL](concept:null) értéket. Ezt és az értékek összehasonlíthatóságát a program az adatbázis leírásából ellenőrzi.", "c.id NOT IN (SELECT o.customer_id FROM orders o)", "NOT EXISTS (SELECT 1 FROM orders o WHERE o.customer_id = c.id)");
        Rewrite("LEFT_JOIN_ANTI_REWRITE", "Pár nélküli sorok keresése NOT EXISTS-szel", "Ha a [LEFT JOIN](concept:join) csak a kapcsolódó sor hiányát vizsgálja, a [NOT EXISTS](concept:exists) közvetlenül leírhatja ezt.", "Ellenőrizni kell a jobb oldali NULL-tesztet, a kapcsolási feltételt és hogy a jobb oldal oszlopai nem szükségesek-e az eredményhez.");
        Rewrite("REDUNDANT_DISTINCT_REWRITE", "Bizonyítottan felesleges DISTINCT elhagyása", "Ha a kimenet a tényleges [kulcsok](concept:keys) alapján már egyedi, a [DISTINCT](concept:distinct) nem változtat az eredményen. Elhagyása felesleges feldolgozást kerülhet el.", "A program az adatbázis kulcsai alapján ellenőrzi az egyediséget. A kapcsolás miatt keletkező ismétléseket is figyelembe veszi.");
        Rewrite("DISTINCT_JOIN_EXISTS_REWRITE", "Kapcsolás és DISTINCT helyett EXISTS", "Ha csak a bal oldali sor és a kapcsolat létezése kell, az [EXISTS](concept:exists) elkerülheti a [JOIN](concept:join) által létrehozott ismétlődő sorokat és azok utólagos kiszűrését.", "Csak akkor alkalmazzuk, ha a kapcsolt tábla adatai nem kellenek a kimenethez, és a megmaradó sorok egyediségét a kulcsok biztosítják.");
        Rewrite("AGGREGATE_FILTER_REWRITE", "Feltételes összesítés FILTER-rel", "A NULL-t eredményező CASE helyett az összesítés FILTER feltételt kap.", "Csak egy WHEN ág, hiányzó vagy NULL ELSE ág, közvetlen oszlop vagy egész konstans, támogatott beépített aggregátum. ELSE 0 és ablakfüggvény nem cserélhető.", "SUM(CASE WHEN paid THEN amount END)", "SUM(amount) FILTER (WHERE paid)");
        Rewrite("REDUNDANT_GROUP_BY_REWRITE", "Csoportosítás a teljes elsődleges kulccsal", "A teljes elsődleges kulcs mellett a tábla többi csoportosító oszlopa elhagyható.", "Egy közvetlen tábla igazolt, nem halasztható elsődleges kulcsa szükséges, összetett kulcsnál minden oszlop. GROUPING SETS, GROUPING és sorszámhivatkozás nem támogatott.", "SELECT id, name, count(*) FROM customers GROUP BY id, name", "SELECT id, name, count(*) FROM customers GROUP BY id");
        Rewrite("INNER_ORDER_BY_REWRITE", "Nem használt belső rendezés elhagyása", "A sorrendet nem használó külső összesítés belső rendezését elhagyjuk.", "Közvetlen külső COUNT/MIN/MAX esetén. Az EXISTS külön egyszerűsítő szabályt kap. LIMIT, OFFSET, DISTINCT, ablakfüggvény és belső függvényhívás mellett megtartjuk.", "SELECT count(*) FROM (SELECT id FROM orders ORDER BY id) q", "SELECT count(*) FROM (SELECT id FROM orders) q");
        Rewrite("DISJOINT_UNION_ALL_REWRITE", "Különböző sorok összefűzése UNION ALL-lal", "A kulcs és a két eltérő szűrőfeltétel igazolja, hogy az ismétlődések szűrése fölösleges.", "Azonos tábla azonos oszlopai, teljes elsődleges kulcs a kimenetben; ugyanarra a kimeneti egész oszlopra két különböző egész konstanssal szűrünk. Tetszőleges UNION nem cserélhető.", "SELECT id FROM customers WHERE id = 1 UNION SELECT id FROM customers WHERE id = 2", "SELECT id FROM customers WHERE id = 1 UNION ALL SELECT id FROM customers WHERE id = 2");
        Rewrite("CTE_INLINING_REWRITE", "CTE materializálás nélkül: mérhető alternatíva", "A NOT MATERIALIZED engedi a CTE és a felhasználó lekérdezés közös optimalizálását.", "PostgreSQL 12+. Nem rekurzív SELECT, függvényhívás, cast, LIMIT, DISTINCT és ablakfüggvény nélkül. Többszöri hivatkozásnál lassabb is lehet.", "WITH x AS MATERIALIZED (SELECT id FROM orders) SELECT id FROM x WHERE id = 1", "WITH x AS NOT MATERIALIZED (SELECT id FROM orders) SELECT id FROM x WHERE id = 1");
        Rewrite("PREAGGREGATE_JOIN_REWRITE", "Összesítés az összekapcsolás előtt", "A jobb oldali sorokat kulcsonként összesítjük, majd az egyedi bal oldali sorhoz kapcsoljuk.", "Külön mérhető alternatíva. Egyszerű INNER JOIN, teljes bal elsődleges kulcs a kapcsolásban és a csoportosításban, közvetlen numerikus aggregátumok. Külső kapcsolás, szűrés és lebegőpontos összegzés nem támogatott.", "", "");
        Rewrite("SCALAR_AGGREGATE_JOIN_REWRITE", "Korrelált összesítések közös JOIN-ban", "Az azonos kapcsolású skalár összesítéseket egyszer csoportosítjuk, majd LEFT JOIN-nal kapcsoljuk vissza.", "Külön mérhető alternatíva. Egy közvetlen külső tábla; közvetlen, numerikus összesítő alkérdések egyenlőségkapcsolattal. A hiányzó COUNT érték bigint típusú 0, más összesítés NULL marad.", "", "");
        Rewrite("COALESCE_FILTER_REWRITE", "Fölösleges NULL-helyettesítés a szűrésben", "A NULL-helyettesítés nélkül is ugyanazok a sorok jutnak át a szűrésen.", "Egy közvetlen tábla igazolt egész vagy numeric oszlopa; két egész konstans, pozitív WHERE/AND-környezet. A helyettesítő érték nem teljesítheti az összehasonlítást. NOT és OR belsejét nem cseréljük.", "WHERE COALESCE(amount, 0) > 100", "WHERE amount > 100");
        Rewrite("GROUPED_DISTINCT_REWRITE", "A csoportosítás mellett fölösleges DISTINCT", "A csoportok már különböző sorokat adnak, ezért a DISTINCT elhagyható.", "Minden közvetlen csoportkulcs azonos alakban szerepeljen a kimenetben. Csak oszlopos kimenet és támogatott beépített aggregátum; GROUPING SETS, ablak és sorokat többszöröző függvény kizárva.", "SELECT DISTINCT customer_id, count(*) FROM orders GROUP BY customer_id", "SELECT customer_id, count(*) FROM orders GROUP BY customer_id");
        Rewrite("EXISTS_SIMPLIFICATION_REWRITE", "A létezésvizsgálat egyszerűsítése", "A létezésvizsgálathoz nem kell egyediséget szűrni, sorokat rendezni vagy egyetlen találatra korlátozni.", "Egyszerű SELECT kimenete SELECT 1-re cserélhető; a pozitív konstans LIMIT elhagyható. Aggregátum, OFFSET, DISTINCT ON, halmazművelet, ablak, függvényhívás és további alkérdés kizárva.", "EXISTS (SELECT DISTINCT id FROM orders ORDER BY id LIMIT 1)", "EXISTS (SELECT 1 FROM orders)");
        Rewrite("MERGE_IN_REWRITE", "IN-listák összevonása", "AND esetén a közös, OR esetén az összes felsorolt értékből készítünk egy IN-listát.", "Azonos igazolt egész vagy numeric oszlop és NULL nélküli egész konstanslisták. Közvetlen WHERE/AND-metszet vagy WHERE-ben, illetve AND-tagként szereplő OR-unió. NOT alá nem lépünk; csak az üres AND-metszet lesz FALSE.", "WHERE id IN (10, 20, 30) AND id IN (20, 30, 40)", "WHERE id IN (20, 30)");
        Rewrite("LEFT_JOIN_INNER_REWRITE", "A szűrés miatt belső kapcsolás is elegendő", "A WHERE kizárja a pár nélküli sorokat, így a LEFT JOIN helyett INNER JOIN használható.", "Két igazolt tábla, támogatott kulcsegyenlőségek és beépített típusú jobb oszlop közvetlen WHERE-összehasonlítása. A WHERE a helyén marad. OR, NULL-t elfogadó feltétel és függvényhívás kizárva.", "", "");
        Rewrite("AND_TO_NOT_IN_REWRITE", "Kizárások összevonása NOT IN-listába", "Az azonos oszlop értékeit kizáró AND-feltételeket egyetlen NOT IN-listával írjuk le.", "Csak közvetlen oszlop és azonos fajtájú, nem NULL egész vagy szövegkonstansok. Beépített összehasonlítást feltételezünk; függvény, cast és változó érték nem támogatott.", "id <> 1 AND id <> 2", "id NOT IN (1, 2)");
        Rewrite("DUPLICATE_ORDER_BY_REWRITE", "Ismétlődő rendezési oszlop elhagyása", "Az ORDER BY-ban ismétlődő oszlop első előfordulását megtartjuk, a későbbi ismétlést elhagyjuk.", "Csak azonos alakú közvetlen oszlophivatkozás. Kifejezés, sorszám, explicit COLLATE és USING operátor nem része az összevonásnak.", "ORDER BY o.id, o.id, o.name", "ORDER BY o.id, o.name");
        Rewrite("COUNT_CONSTANT_REWRITE", "Konstans számlálása helyett COUNT(*)", "A nem NULL egész konstans minden bemeneti sornál számít, ezért a COUNT(*) világosabban fejezi ki a célt.", "Csak közvetlen egész konstans beépített COUNT hívásban. DISTINCT, NULL, cast és aggregátumon belüli ORDER BY nem támogatott. A FILTER és OVER változatlan.", "SELECT count(1) FROM orders", "SELECT count(*) FROM orders");
        Rewrite("DISTINCT_ROW_NUMBER_REWRITE", "DISTINCT helyett sorszámozás: mérhető alternatíva", "A [köztes eredményben](concept:cte) minden kimeneti oszlop együttes értéke szerint [sorszámozunk](concept:window), majd csoportonként egy sort tartunk meg. Ez azonos értékű ismétléseket szűr, nem a legfrissebb sort választja ki.", "Kísérleti alternatíva: materializálást és rendezést is hozzáadhat, ezért lassabb is lehet. Az [eredményazonosságot és futásidőt](concept:benchmark) külön ellenőrizd. PostgreSQL 12+ szükséges.");

        Rewrite("EXPERIMENTAL_REWRITE", "Opcionális átírások kipróbálása", "Ezek a választások a feladat jelentését is megváltoztathatják. Te döntöd el, melyik illik a célodhoz; a program először külön SQL-változatot készít belőlük.", "A változat elkészítése nem futtatja a lekérdezést. A mérést külön indíthatod, miután átnézted az SQL-t.");
        Rewrite("EXPERIMENTAL_DISTINCT_REWRITE", "DISTINCT elhagyása saját döntéssel", "Ha megengedettek az ismétlődő sorok, elmaradhat a [DISTINCT](concept:distinct) rendezési vagy egyediség-ellenőrzési munkája. Ez más feladat, mint amikor a program kulcsok alapján bizonyítja az egyediséget.", "Ugyanaz a sor többször is megjelenhet. Csak akkor válaszd, ha ez megfelel a feladatnak.", "SELECT DISTINCT customer_id FROM orders", "SELECT customer_id FROM orders");
        Rewrite("EXPERIMENTAL_CASE_REWRITE", "Keresés a betűméret átalakítása nélkül", "A LOWER vagy UPPER elhagyásával az eredeti szövegre szűrünk. A feltételhez egy megfelelő [index](concept:index) közvetlenebbül használható lehet.", "A kis- és nagybetűs értékek más találatokat adhatnak. Például az Anna és anna nem feltétlenül számít egyezőnek.", "lower(name) = 'anna'", "name = 'anna'");
        Rewrite("EXPERIMENTAL_PREFIX_REWRITE", "Keresés csak a szöveg elején", "A kezdő % eltávolításával ismertté válik, hogyan kezdődik a keresett szöveg. Ez megfelelő [B-fa indexszel](concept:btree) szűkebb keresést tehet lehetővé.", "A '%alma%' megtalálja a vadalma szót is, az 'alma%' már nem. Csak akkor válaszd, ha a szöveg elején szeretnél keresni.", "name LIKE '%alma%'", "name LIKE 'alma%'");
        Rewrite("EXPERIMENTAL_COLUMNS_REWRITE", "Csak a szükséges oszlopok lekérése", "Kevesebb oszlop esetén kevesebb adatot kell továbbítani és a későbbi műveletekben kezelni. Ha minden szükséges adat benne van egy [indexben](concept:index), a táblasorok olvasásának egy része is elmaradhat.", "A kihagyott oszlopok eltűnnek az eredményből. DISTINCT mellett a sorok száma is változhat.", "SELECT * FROM orders", "SELECT id, customer_id FROM orders");

        Rewrite("COMBINED_REWRITE", "Több támogatott átírás egymás után", "A változat több külön ellenőrzött szabályt alkalmaz sorrendben. A részletekben minden lépés saját indoka megtekinthető.", "A lépések hatása összefügghet. Az egész változat [eredményazonosságát és futási idejét](concept:benchmark) is ellenőrizd; a részidők nem feltétlenül adhatók össze.");
        items.Add(new("trigram-search", "Részszöveges keresés trigramindexszel", SqlObservations,
            "A szöveg belsejében is kereső LIKE/ILIKE mintához a pg_trgm bővítmény GIN vagy GiST indexe adhat keresési lehetőséget, amikor a hagyományos [B-fa](concept:btree) nem tud megfelelő tartományt kijelölni.",
            "Ez vizsgálati javaslat, nem automatikus indexlétrehozás. A minta, a találatok száma és az index fenntartásának költsége is számít.", Rules: ["TRIGRAM_SEARCH_CANDIDATE"])
        { Sections = SqlBasicKnowledgeSections.For("trigram-search") });
        items.Add(new("foreign-key-index", "Idegen kulcs keresését segítő index", SqlObservations,
            "Az idegen kulcs hivatkozást ír elő, de a hivatkozó oszlopokra nem készít automatikusan keresési [indexet](concept:index). Egy megfelelő index segítheti a kapcsolásokat és a hivatkozott sor módosításakor szükséges ellenőrzést.",
            "A meglévő összetett index is elég lehet. Új index csak a tényleges használat és fenntartási költség vizsgálata után indokolt.", Rules: ["FOREIGN_KEY_INDEX_CANDIDATE"])
        { Sections = SqlBasicKnowledgeSections.For("foreign-key-index") });

        items.Add(new("count-case-non-null", "A COUNT és a CASE nulla értéke", SqlObservations,
            "A COUNT az összes nem NULL értéket számolja: a CASE által visszaadott 0 is beleszámít.",
            "Ha csak bizonyos sorok számát szeretnéd, FILTER vagy megfelelő NULL ág lehet szükséges. A kívánt jelentést nem változtatjuk meg automatikusan.", Rules: ["COUNT_CASE_NON_NULL"])
        {
            Sections = [new("Miért félrevezető?", "A COUNT(CASE WHEN paid THEN 1 ELSE 0 END) nem a fizetett sorokat számolja, hanem minden olyan sort, amely az összesítés bemenetébe került. A 0 szám ugyanúgy jelen lévő érték, mint az 1; csak a NULL marad ki."),
                new("Szándék és forrás", "Ha a cél a fizetett sorok száma, COUNT(*) FILTER (WHERE paid) fejezi ki. Nem választjuk ezt automatikusan, mert az eredmény megváltozik. Forrás: https://www.postgresql.org/docs/18/functions-aggregate.html")]
        });
        items.Add(new("unordered-aggregate", "A tömbök és összefűzött szövegek sorrendje", SqlObservations,
            "Az array_agg és string_agg eredménye függ az összesítésbe érkező elemek sorrendjétől.",
            "Csak akkor kell külön rendezés, ha számít az elemek sorrendje. A kívánt sorrendet nem tudjuk az SQL-ből kitalálni.", Rules: ["UNORDERED_AGGREGATE"])
        {
            Sections = [new("Hol legyen a rendezés?", "Például array_agg(id ORDER BY id), illetve string_agg(name, ', ' ORDER BY name, id) ad helyben meghatározott sorrendet. A külső SELECT ORDER BY része a kész eredménysorokat rendezi, nem a tömbön vagy szövegen belüli elemeket."),
                new("Mikor nincs szükség javításra?", "Ha a fogyasztó számára lényegtelen a sorrend, a lekérdezés rendben lehet. A jelzés ezért szándékellenőrzés, nem automatikus hiba vagy lassulási állítás. Az ablakos hívásokat külön kell értelmezni; itt nem jelöljük őket. Forrás: https://www.postgresql.org/docs/18/functions-aggregate.html")]
        });

        items.Add(new("count-after-left-join", "Számlálás LEFT JOIN után", SqlObservations, "A COUNT(*) a pár nélküli bal oldali sort is megszámolhatja.", "Ha a jobb oldali találatok száma kell, vizsgáld meg egy igazoltan nem NULL jobb oldali azonosító számlálását. Nem írjuk át automatikusan.", Rules: ["COUNT_AFTER_LEFT_JOIN"])
        { Sections = [new("Példa és jelentés", "A LEFT JOIN találat nélkül is előállít egy sort NULL jobb oldali mezőkkel. Egy ügyfélcsoportban a COUNT(*) ilyenkor 1, miközben a COUNT(o.id) 0 lehet. Ez nem bizonyít hibát: az elvárt eredményt a lekérdezés célja dönti el."), new("Felismerés és korlát", "Két közvetlen tábla egyszerű LEFT JOIN-ja, bal oldali oszlopok szerinti csoportosítással. WHERE, HAVING, FILTER, ablak, összetett kimeneti kifejezés és COUNT(oszlop) nélkül. Forrás: https://www.postgresql.org/docs/18/functions-aggregate.html")] });
        items.Add(new("integer-division", "Egészosztás és elvesző törtrész", SqlObservations, "Két egész operandus osztása elhagyja a törtrészt; arányoknál ez félrevezető lehet.", "Törtrészhez az osztás előtt alakíts legalább egy operandust numeric típusra. Az egész eredmény lehet szándékos, ezért nem módosítjuk automatikusan.", Rules: ["INTEGER_DIVISION"])
        { Sections = [new("Példa és jelentés", "A 3 / 10 * 100 eredménye 0, mert előbb egészosztás történik. A 3::numeric / 10 * 100 megőrzi a törtrészt. Az osztás eredményének utólagos numeric castja már nem hozza vissza az elveszett információt. Lebegőpontos vagy numeric operandus esetén nincs ilyen egészosztásos csonkolás."), new("Felismerés és korlát", "Egész literál, explicit beépített egész típusú cast vagy közvetlen oszlop. Ismeretlen oszloptípusnál feltételes jelzés; egyértelmű táblametaadat pontosíthatja. Forrás: https://www.postgresql.org/docs/18/functions-math.html")] });
        foreach (var article in KnowledgeCatalog.Articles)
        {
            var ruleText = article.RuleIds.FirstOrDefault() is { } id ? FindingTextCatalog.Get(id, article.Summary, article.Risk) : null;
            items.Add(new(article.Id, article.Title, DetailedCategory(article.Id), ruleText?.Summary ?? article.Summary,
                ruleText?.NextStep ?? article.Risk, Rules: article.RuleIds, DetailedArticleId: article.Id)
            { Sections = Array.AsReadOnly(article.Sections) });
        }
        foreach (var id in FindingTextCatalog.RuleIds.Where(id => items.All(a => !a.RuleIds.Contains(id))))
        {
            var text = FindingTextCatalog.Get(id, "", "");
            items.Add(new("finding-" + id.ToLowerInvariant(), ObservationTitle(id), ObservationCategory(id), text.Summary, text.NextStep, Rules: [id])
            { Sections = SqlBasicKnowledgeSections.For(id) });
        }
        return items.AsReadOnly();
    }

    private static string DetailedCategory(string id) => id switch
    {
        "aggregate-null" or "window-frames" or "composite-index" or "partial-index" => Basics,
        "row-estimates" or "scan-choice" or "index-only" or "bitmap-recheck" or "filter-removal" or
        "join-strategies" or "join-filter" or "sort-memory" or "hash-memory" or "cte-materialization" or
        "buffers" or "loops-time" or "parallel-workers" or "jit-planning" or "statistics-maintenance" => ExplainObservations,
        _ => SqlObservations
    };
    private static string ObservationCategory(string id) => id switch
    {
        "RANDOM_ORDERING_WITH_SPILL" or "CONCATENATION_WITH_HIGH_REMOVAL" or "CASE_FILTER_WITH_HIGH_REMOVAL" => ExplainObservations,
        _ => SqlObservations
    };
    private static string ObservationTitle(string id) => id switch
    {
        "CONCATENATION_IN_PREDICATE" => "Összefűzött szöveg a szűrésben",
        "CASE_IN_PREDICATE" => "CASE alapú feltételes szűrés",
        "RANDOM_ORDERING" => "Véletlen rendezés: ORDER BY random()",
        "RANDOM_ORDERING_WITH_SPILL" => "Véletlen rendezés lemezhasználattal",
        "CONCATENATION_WITH_HIGH_REMOVAL" => "Sok kiszűrt sor összefűzött szöveg keresésekor",
        "CASE_FILTER_WITH_HIGH_REMOVAL" => "Sok kiszűrt sor CASE feltételnél",
        _ => throw new InvalidOperationException($"Hiányzó tudástári cím: {id}")
    };
}
