# SQL-feldolgozás és átírás: működés és hibakeresés

Ez a leírás a jelenlegi implementációt követi. A példák SQL-részletei a változtatás lényegét mutatják: a parser visszaalakítója eltérő nagybetűzést, zárójelezést és például `DATE '2025-01-01'` helyett `'2025-01-01'::date` alakot írhat. Egy javaslat elkészülése még nem eredményellenőrzés és nem teljesítménymérés.

## 1. Három külön feladat: felismerés, magyarázat, átírás

| Réteg | Bemenet → kimenet | Mit végez? | Hol érdemes elkezdeni az olvasását? |
|---|---|---|---|
| Collector, azaz előfordulásgyűjtő | AST-csomópont + bejárási környezet → `SqlStatementSummary` mezői | Felismeri az SQL alakját, rögzíti az érintett oszlopot, operátort és forráspozíciót. Az SQL változatlan marad. | [SqlAstCollectorFactory][collector-factory], [CollectorBase][collector-base] |
| Elemzési szabály | `SqlStatementSummary` → `SqlAnalysisFinding` | A felismeréshez felhasználói magyarázatot, súlyosságot és azonosítót rendel. Nem feltétlenül létezik hozzá automatikus javítás. | [SqlAnalysisService][analysis-service], [RuleCatalog][catalog] |
| Átírási szabály | SQL + szükség szerint tábla-metaadat → `SqlRewriteSuggestion` | Saját AST-másolaton módosít, majd új SQL-t állít elő. Rögzíti az előfeltételeket és a további ellenőrzés metaadatigényét. | [SqlRewriteService][rewrite-service], [SqlRewriteRuleFactory][rewrite-factory] |

Például a `NullComparisonCollector` felismeri az `x = NULL` alakot, és az elemzési réteg figyelmeztethet rá. Ez nem jelenti azt, hogy az átírómotor önkényesen `x IS NULL` alakra cseréli: az utóbbi más sorokat választhatna ki. Hasonlóképpen a `COUNT_FOR_EXISTENCE` megfigyelés tágabb mintát is elfogadhat, mint a `COUNT_EXISTENCE_REWRITE` automatikus szabály.

Az EXPLAIN-csomópontok megfigyelése egy további, külön út: a `PlanAnalysisService` a végrehajtási terv adatait elemzi. A collectorok forráspozíciói és predikátum-ujjlenyomatai később segíthetik az SQL-megfigyelés és a tervbeli jel összekapcsolását.

## 2. A szövegtől az összefoglalóig

A [PostgreSqlQueryService.ParseSummary][query-service] a feldolgozás fő belépési pontja. A tényleges sorrend:

1. A [PostgreSqlQueryParser.Parse][parser] ellenőrzi a bemenetet, majd meghívja a külső csomag `PgSqlParser.Parser.Parse` műveletét. A `ValidateInput` a NUL karaktert és az érvénytelen Unicode-bemenetet zárja ki. A `Read` a csomag hibáját egységes `FormatException` alakban adja tovább.
2. A `ParseResult.Stmts` minden utasításához külön `SqlStatementSummary` készül. A parser bájtos helyadatait az alkalmazás karakterpozícióra váltja, hogy a C# szövegéből a megfelelő utasítást lehessen kiemelni.
3. SELECT esetén a parser `Walk()` bejárása minden csomópontot átad a regisztrált collectoroknak. A `CollectorBase<TNode>` csak a megfelelő típusú csomóponton hívja a konkrét `CollectNode` metódust.
4. A collectorok ugyanannak az utasításnak az összefoglalójába írnak. A `QueryBlockCollector` a felső SELECT szerkezetét adja; a `PredicateCorrelationCollector` már ezekre az adatokra is épít. Ezért a gyárban az előbbi első, az utóbbi utolsó.
5. A [SqlAnalysisService.Analyze][analysis-service] az összefoglalókon futtatja a regisztrált elemzési szabályokat. Az eredmény szöveges megfigyelések listája, nem átírt SQL.

A parser AST-je a forrás szintaxisát ismeri, de önmagában nem tudja a tényleges adatbázisoszlop típusát, nullázhatóságát vagy kulcsait. Az, hogy egy AST-csomópont `ColumnRef`, még nem bizonyítja, hogy egész számot vagy dátumot tartalmaz.

### A collectorok között hol keress egy jelenséget?

A fájlok a [Collectors könyvtárban][collectors] vannak.

| Terület | Konkrét osztályok | Fontos határ |
|---|---|---|
| Oszlopon végzett művelet | `ArithmeticOnColumnCollector`, `CastOnColumnCollector`, `FunctionOnColumnCollector`, `ConcatenationCollector` | A támogatott WHERE/ON alakokat gyűjtik; egy függvény neve önmagában nem teljesítményprobléma. |
| Dátum és szöveg | `YearExtractionCollector`, `DateTruncCollector`, `LikeCollector` | Az oszloptípus igazolása későbbi lépés. A LIKE minta escape-kezelése közös olvasót használ. |
| Paraméter és logika | `CaseInPredicateCollector`, `OptionalParameterFilterCollector`, `PredicateSimplificationCollector` | Ugyanazt a paramétert vagy ugyanazt az oszlopot kell azonosítani, nem elég hasonló szöveget találni. |
| NULL és létezés | `NullComparisonCollector`, `NotInWithNullLiteralCollector`, `NotInSubqueryCollector`, `CountForExistenceCollector` | A NULL jelentését az elemzés nem írhatja át a felhasználó szándékának feltételezésével. |
| Lekérdezésszerkezet | `QueryBlockCollector`, `WildcardProjectionCollector`, `DistinctCollector`, `UnionDeduplicationCollector`, `NaturalJoinCollector` | A felső és belső SELECT nem ugyanaz a hatókör. Egyszerű EXISTS-ben a kimeneti `*` nem kap fölösleges oszlopbetöltésre utaló jelzést. |
| Rendezés és csoportosítás | `LimitCollector`, `OffsetCollector`, `RandomOrderingCollector`, `RowFilterInHavingCollector` | A HAVING-ből mozgatható feltétel csoportkulcsra hivatkozik, és önálló vagy AND alatti tag. |
| Kapcsolatok és korreláció | `PossibleCartesianProductCollector`, `CorrelatedScalarCollector`, `PredicateCorrelationCollector` | Az aliasok árnyékolását és a SELECT-szinteket külön kezelik. Ismeretlen kapcsolatból nem következtetnek biztos keresztszorzatra. |
| Jelentésbeli figyelmeztetések | `SemanticSafetyCollector` | Egészosztás, éjfélre eső BETWEEN-határ, mindig nem NULL CASE számlálása, sorrend nélküli aggregálás, DISTINCT ON döntetlenje, LEFT JOIN utáni szűrés és számlálás. Ezek jelzések, nem általános automatikus javítások. |

A `PossibleCartesianProductCollector.Connections` feltételáganként táblacsoportokat tart nyilván. Az AND összeadja az összekötéseket; az OR külön alternatívákat jelent. A legfeljebb 64 mélység/alternatíva korlát a kombinációk elszaporodását állítja meg. A `null` visszatérés itt azt jelenti, hogy a kapcsolat nem dönthető el a támogatott mintából; nem azt, hogy biztosan nincs kapcsolat.

## 3. Az átírómotor tényleges hívási útja

```mermaid
flowchart TD
    A["SQL-szöveg és kijelölt utasítás"] --> B["Online metaadat-előkészítés"]
    A --> C["Offline előkészítés"]
    B --> D["SqlRewriteService"]
    C --> D
    D --> E["Automatikus lépések összevonása"]
    D --> F["Külön alternatívák"]
    E --> G["AST-másolat módosítása"]
    F --> G
    G --> H["Deparse és újraparzolás"]
    H --> I["Javaslat és előfeltételek"]
    I --> J["Online metaadat-újraellenőrzés"]
    J --> K["Eredményellenőrzés és mérés"]
```

### Belépés a felületről

| Mód | Hívási út | Mi a különbség? |
|---|---|---|
| Online SQL | [QuickOptimizationViewModel.AnalyzeSqlCoreAsync][quick-vm] → `_workflow.AnalyzeSqlAsync` → [MetadataRewritePreparationService.SuggestAsync][preparation] → `SqlRewriteService.SuggestCombinedStatement` | A tábla-metaadat betöltése után a kulcsokra és NULL-mentességre épülő szabályok is kaphatnak bemenetet. A felület `PublishRewriteSuggestions` hívása teszi közzé az eredményt. |
| Offline SQL | [OfflineAnalysisViewModel.SuggestSqlAsync][offline-vm] → `SqlRewriteService.SuggestCombinedStatement` | Ugyanaz a motor metaadat nélkül. Kapcsolati átírás nem készül; egyes típusfüggő javaslatok ellenőrizetlen előfeltétellel megjelenhetnek. |
| Rutinból kiemelt SELECT | [RoutineOptimizationPlanner.Extract/Rewrite][routine-planner], online esetben `MetadataRewritePreparationService.PrepareRoutineAsync` → `SqlRewriteService.SuggestCombined` | A rutin paraméterei védett, típusos helyőrzőkként kerülnek a motorba. Utána `RestoreBindings` visszaállítja a rutinbeli neveket. A motor itt a kiemelt SQL-lekérdezést látja. |

Rutin esetén a séma nélküli táblanevekhez az előkészítő nem készít kulcsokra épülő átírást: a tárolt törzs más hívó keresési útvonalán másik táblára mutathat. A teljes PL/pgSQL feldolgozása és a SELECT visszaillesztése a rutinréteg feladata; a jelen dokumentumban leírt szabályok ettől függetlenül működnek.

### Egy automatikus javaslat összeállítása

A [SqlRewriteService.SuggestCombined][rewrite-service] `current` változója kezdetben az eredeti SQL. A metódus a katalógus sorrendjében az első alkalmazható automatikus lépést választja ki, hozzáadja a `steps` listához, majd az új SQL-en elölről kezdi a keresést. Így például egy OR-lánc előbb IN-listává, ismétlések eltávolítása után egyelemű listává, végül egyenlőséggé egyszerűsödhet.

A folyamat akkor áll meg, amikor nincs új automatikus lépés. A `visited` halmaz az ismétlődő SQL-állapotot, a `MaximumCombinedSteps` értéke a 256-nál hosszabb láncot állítja meg. Ezek hibát adnak; nem adnak vissza csendben egy tetszőleges félkész láncot. Egy lépés közvetlen javaslat marad; több lépés `COMBINED_REWRITE` azonosítót és `AppliedSteps` listát kap.

A `SuggestCombinedStatement` először a `TextStart`/`TextLength` tartományból kiemeli a kiválasztott utasítást. Az összevont automatikus eredmény mellé külön gyűjti az alternatívákat. Az alternatívák itt az eredeti utasításból indulnak, nem az összevont eredmény végére fűződnek. A `Suggest` ezzel szemben minden szabály külön jelöltjét adja vissza ugyanarra a bemenetre; jól használható egy szabály elkülönített teszteléséhez.

A regisztráció és sorrend forrása a [RuleCatalog.EngineRewrites][classification]. A [SqlRewriteRuleFactory.Create][rewrite-factory] rendeli hozzá az azonosítóhoz a tényleges osztályt. A gyár egyetlen legutóbbi SQL parse-eredményét osztja meg a szabályok között. Ez olvasott bemenet: a szabályok a módosításhoz másolatot készítenek.

### A három közös átírási alap

| Alap | A fontos metódusok | Módosítás menete |
|---|---|---|
| [PredicateRewriteRule][predicate-base] | `Suggest`, `Candidates`, a konkrét `Rewrite` | SELECT-szintenként bejárja a WHERE/HAVING/ON logikai feltételeket. Először csak a jelölt feltételt másolja. Feloldja a szükséges oszlopot, és ha létrejön helyettesítő, teljes AST-másolatban az ugyanazon bejárási helyen álló csomópontot cseréli. Egy jelölt egy feltétel cseréje. |
| [StructuralRewriteRule][structural-base] | `Suggest`, a konkrét `Rewrite` | A teljes parse-eredményt másolja, azon végez szerkezeti cserét. A `bool` eredmény jelzi, történt-e változás. Egy konkrét szabály egy menetben több megfelelő előfordulást is módosíthat. |
| [RelationalRewriteRule][relational-base] | `Suggest`, `ResolveTableNames`, `Supports`, `Rewrite` | Előbb a tábla-metaadat és a névfeloldás szükséges. SELECT-szintenként külön másolaton vizsgálja a kulcsokat, típusokat, NULL-mentességet és a kapcsolatok alakját. A javaslat későbbi friss metaadat-ellenőrzést is igényel. |

A `HavingGroupKeyRewriteRule` és a `DistinctRowNumberRewriteRule` közvetlenül a `PostgreSqlRewriteRule` alapra épül, saját jelöltképzéssel. Az `AggregateJoinRewriteRule` a kapcsolati alap két aggregációs alternatívájának közös segédje.

A [RewriteAst.QueryScopes][ast-helper] kizárja az adatmódosító CTE-t, SELECT INTO-t és zároló SELECT-et. A `Predicates` a kiválasztott SELECT saját logikai fáján dolgozik; nem sétál át észrevétlenül az allekérdezésbe. A belső SELECT külön hatókörként következhet. A `Conjuncts` csak az AND-láncot bontja fel, OR/NOT alatt nem állítja, hogy egy feltétel szabadon mozgatható.

A [RewriteColumnResolver.Resolve][column-resolver] a típusfüggő predikátumszabályok érintett oszlopát köti fizikai táblához. Több lehetséges tábla, CTE, eltakart alias vagy külső hatókörre utaló, helyben fel nem oldható név esetén nem találgat. Ezért egy többtáblás `WHERE x + 1 > 10` nem feltétlenül kap javaslatot, míg a minősített `WHERE b.x + 1 > 10` igen.

A generált SQL-t a `Parser.Deparse` állítja elő. A szabály újra parzolja, mielőtt visszaadja. Ez szintaktikai ellenőrzés: az adatbázisban létező objektumokat és a két eredmény egyezését nem bizonyítja. A megjegyzések és a forrás eredeti tördelése nem része a megőrzött AST-nek.

## 4. A regisztrált átírások

A következő táblázatokban az „automatikus” a motor összevonható kimenetét jelöli. A típusfüggő és kapcsolati szabályok is kerülhetnek ebbe a láncba, de előfeltételeik ettől nem tűnnek el. A kódban minden szabály saját `Preconditions` vagy általános előfeltétel-szöveget is ad.

### Predikátumok és listák

| Osztály / azonosító | Támogatott változtatás | Típuskorlát, védelem és kihagyott eset |
|---|---|---|
| [ArithmeticEqualityRewriteRule][rw-ArithmeticEqualityRewriteRule] / `ARITHMETIC_EQUALITY_REWRITE` | `x + 2 > 10` → `x > 8`; kivonás és fordított összehasonlítás is. | Közvetlen oszlop és int32 literálok; az új határnak int32-ben kell maradnia. Beépített egész/numeric típust igényel. Nem általános algebrai motor: szorzást, osztást, lebegőpontot nem ír át. Az eredeti kifejezés túlcsordulásmentességét a metaadat nem bizonyítja. |
| [LikeLiteralRewriteRule][rw-LikeLiteralRewriteRule] / `LIKE_LITERAL_REWRITE` | Wildcard nélküli LIKE/NOT LIKE → `=`/`<>`; az escape-ek után kapott tényleges literállal. | Közvetlen oszlop vagy rajta egy LOWER/UPPER, text/varchar típusigény. Aktív `%`/`_`, ILIKE és egyéni sémában lévő függvény nem támogatott. A kolláció előfeltétele külön marad. |
| [BooleanCaseRewriteRule][rw-BooleanCaseRewriteRule] / `BOOLEAN_CASE_REWRITE` | `CASE WHEN flag THEN 1 ELSE 0 END = 1` → `flag IS TRUE`, illetve megfelelő `IS NOT TRUE` alak. | Egyágú CASE, közvetlen bool oszlop és 0/1 kimenetek. A NULL az ELSE ágra jut; ezért nem elég egyszerű `flag` vagy `NOT flag` kifejezést írni. |
| [OrToInRewriteRule][rw-OrToInRewriteRule] / `OR_TO_IN_REWRITE` | `x=1 OR x=2` → `x IN (1,2)`. | Minden OR-tag ugyanazt az oszlopot hasonlítja homogén, nem NULL egész- vagy szövegliterálhoz. Vegyes oszlop, típus vagy összetett ág nem támogatott. |
| [SingletonInRewriteRule][rw-SingletonInRewriteRule] / `SINGLETON_IN_REWRITE` | `x IN (1)` → `x=1`; NOT IN → `<>`. | Egy egyszerű érték: literál, paraméter vagy ilyen érték explicit castja. A NULL megengedett, de az eredmény `x = NULL`, nem `IS NULL`, hogy a háromértékű logika megmaradjon. |
| [DuplicateInRewriteRule][rw-DuplicateInRewriteRule] / `DUPLICATE_IN_REWRITE` | `x IN (1,1,2)` → `x IN (1,2)`; NOT IN esetén is. | Homogén, nem NULL egész/szöveg lista. Pontos literálegyezés alapján dolgozik, első előfordulási sorrendben; kolláció szerinti hasonlóságot nem feltételez. |
| [AndToNotInRewriteRule][rw-AndToNotInRewriteRule] / `AND_TO_NOT_IN_REWRITE` | `x<>1 AND x<>2` → `x NOT IN (1,2)`. | Ugyanaz a közvetlen oszlop és homogén, nem NULL literálok. Az AND más célú tagjai megmaradnak. |
| [MergeInRewriteRule][rw-MergeInRewriteRule] / `MERGE_IN_REWRITE` | Azonos oszlop IN-listáit AND alatt metszi, OR alatt egyesíti. Üres metszet → `FALSE`. | Metaadatból igazolt beépített egész/numeric oszlop, egész listaértékek. Az összevonás a megfelelő logikai ágon belül marad. Szöveges összehasonlítások kollációs egyenértékűségét nem kezeli. |
| [CoalesceFilterRewriteRule][rw-CoalesceFilterRewriteRule] / `COALESCE_FILTER_REWRITE` | `COALESCE(x,0)>10` → `x>10`. | Metaadatból igazolt egész/numeric oszlop; egész helyettesítő és határ. Csak akkor, ha a helyettesítő biztosan nem teljesíti a feltételt. WHERE/AND szűrési helyzetben a NULL és FALSE egyaránt kiesik; tetszőleges NOT vagy kimeneti kifejezésben ezt nem feltételezi. |

### Dátumok

| Osztály / azonosító | Támogatott változtatás | Típuskorlát, védelem és kihagyott eset |
|---|---|---|
| [DateCastRangeRewriteRule][rw-DateCastRangeRewriteRule] / `DATE_CAST_RANGE_REWRITE` | `ts::date = DATE '2025-01-01'` → `ts >= DATE '2025-01-01' AND ts < DATE '2025-01-02'`. Más összehasonlítás és BETWEEN is. | Date/timestamp/timestamptz oszlop; DATE vagy ISO napliterál, illetve ismert date paraméter. Véges dátum és ábrázolható következő nap előfeltétel. Időzónás adatnál azonos munkamenet-időzóna és a különleges napkezdetek ellenőrzése szükséges. Ismeretlen paramétertípus nem támogatott. |
| [YearRangeRewriteRule][rw-YearRangeRewriteRule] / `YEAR_RANGE_REWRITE` | EXTRACT/year vagy date_part/year → év eleji/rákövetkező év eleji határ. | Date/timestamp/timestamptz oszlop; 1–9998 egész literál vagy ismert int2/int4 paraméter. A paraméteres egyszerű változat 1–9998 és NULL bemenetre szól. Nem következtet a rutin korábbi IF ellenőrzéséből, és nem támogat bigint/numeric paramétert vagy más dátumrészt. |
| [DateTruncRangeRewriteRule][rw-DateTruncRangeRewriteRule] / `DATE_TRUNC_RANGE_REWRITE` | `date_trunc('month',ts)=TIMESTAMP '2025-01-01'` → januári intervallum. | Igazolt, időzóna nélküli timestamp oszlop. Second/minute/hour/day/week/month/quarter/year egység; a literálnak az időszak elejére kell esnie. Date/timestamp paraméternél CASE ellenőrzi az illeszkedést, más esetben megőrzi az eredeti feltételt. Timestamptz, century, egyéni függvény nem támogatott. |
| [FormattedDateRangeRewriteRule][rw-FormattedDateRangeRewriteRule] / `TO_CHAR_DATE_RANGE_REWRITE` | `to_char(ts,'YYYY-MM')='2025-01'` → az adott hónapnak megfelelő tartományok. | Igazolt timestamp oszlop, `YYYY`, `YYYY-MM`, `YYYY-MM-DD` formátum és pontos literál, 1–4712 év. A formátum nem tartalmaz korszakot, ezért Kr. u. és Kr. e. ág is készül. NOT alatti predikátumot kihagy, mert az infinity NULL-eredményének jelentése eltérhet. A kollációt a típusellenőrzés nem igazolja. |

A `DatePredicate.Range` választja ki az összehasonlító operátorhoz tartozó nyitott/zárt határokat. A `DateCastRangeRewriteRule` és a `YearRangeRewriteRule` új paraméteres javaslatai nem kapnak általános, összetett CASE burkolatot. A `OriginalDatePredicate`/`OriginalYearPredicate` csak a korábbi generátor pontos CASE-alakját ismeri fel és egyszerűsíti újra. Ez nem tetszőleges, felhasználó által írt CASE optimalizálása. A `date_trunc` paraméteres CASE-e más célt szolgál: az időszakhoz nem illeszkedő összehasonlítás értelmét őrzi meg.

### Létezés, kapcsolatok és egyediség

| Osztály / azonosító | Támogatott változtatás | Típuskorlát, védelem és kihagyott eset |
|---|---|---|
| [CountExistenceRewriteRule][rw-CountExistenceRewriteRule] / `COUNT_EXISTENCE_REWRITE` | `(SELECT count(*) FROM ...) > 0` → EXISTS; `=0` → NOT EXISTS; néhány azonos értelmű 0/1 küszöb is. | Egyszerű aggregáló allekérdezés, csoportosítás, rendezés, lapozás, DISTINCT és ablak nélkül. A szűrésben függvény, további allekérdezés vagy nem védett paramétercast kizárt a korai leállás miatt. COUNT(oszlop) helyi minősített oszlopot követel, és `IS DISTINCT FROM NULL` szűrést kap. |
| [ExistsSimplificationRewriteRule][rw-ExistsSimplificationRewriteRule] / `EXISTS_SIMPLIFICATION_REWRITE` | Egyszerű EXISTS-ben `SELECT 1`, fölösleges DISTINCT/ORDER BY és pozitív literál LIMIT eltávolítása. | Nincs OFFSET, GROUP BY/HAVING, ablak, CTE, setop vagy DISTINCT ON. LIMIT 0 nem hagyható el. Ismeretlen kiértékelésű függvény, allekérdezés és általános cast miatt kihagyhatja a jelöltet. |
| [NotInExistsRewriteRule][rw-NotInExistsRewriteRule] / `NOT_IN_EXISTS_REWRITE` | Egy- vagy többoszlopos NOT IN allekérdezés → korrelált NOT EXISTS. | Mindkét oldal minden összehasonlított oszlopa igazoltan nem NULL és azonos támogatott kulcstípusú. Az aliasok különböznek, a belső lekérdezés egyszerű. NULL vagy ismeretlen nullázhatóság esetén nincs javaslat. A külső rendezés/lapozás megmaradhat. |
| [LeftJoinAntiRewriteRule][rw-LeftJoinAntiRewriteRule] / `LEFT_JOIN_ANTI_REWRITE` | LEFT JOIN + jobb oldali `IS NULL` találathiány → NOT EXISTS. | A vizsgált jobb oszlop ténylegesen NOT NULL. A kimenet és a megmaradó szűrés csak bal oldali; nincs DISTINCT. A JOIN kulcspárjai ellenőrzött típusúak. Nullable jobb oszloppal nem bizonyítható a találat hiánya. |
| [LeftJoinInnerRewriteRule][rw-LeftJoinInnerRewriteRule] / `LEFT_JOIN_INNER_REWRITE` | Jobb oldali NULL-okat kizáró WHERE mellett LEFT JOIN → INNER JOIN. | Metaadatból igazolt, támogatott jobb oszlop konstans összehasonlítása, AND alatti szűrés; a JOIN egyenlőségei is ellenőrzöttek. A WHERE változatlan marad. Ismeretlen függvény/cast, USING/NATURAL alak nem kerül bele a bizonyításba. |
| [RedundantDistinctRewriteRule][rw-RedundantDistinctRewriteRule] / `REDUNDANT_DISTINCT_REWRITE` | Teljes elsődleges kulcsot megjelenítő egytáblás SELECT-ből DISTINCT eltávolítása. | Használható elsődleges kulcs és támogatott kimeneti oszlopok szükségesek. A `*` csak a bizonyításhoz bomlik oszlopokra; a kimeneti csillag megmaradhat. Szűrés/rendezés/lapozás megmaradhat, aggregálás/ablak nem támogatott. |
| [DistinctJoinExistsRewriteRule][rw-DistinctJoinExistsRewriteRule] / `DISTINCT_JOIN_EXISTS_REWRITE` | Csak bal oldali adatot adó DISTINCT + INNER JOIN → EXISTS. | A bal kimenet teljes, igazolt elsődleges kulcsot tartalmaz, így a DISTINCT elhagyása bizonyítható. A megmaradó szűrés bal oldali. Jobb oldali kimeneti oszlopot nem helyettesít létezésvizsgálattal. |
| [UnionAllRewriteRule][rw-UnionAllRewriteRule] / `DISJOINT_UNION_ALL_REWRITE` | Két bizonyítottan különálló UNION-ág → UNION ALL. | Ugyanaz a fizikai tábla, azonos kimeneti oszlopok és teljes elsődleges kulcs. Ugyanazon megjelenített egész oszlop különböző egész konstansai zárják ki az átfedést. Általános intervallum- vagy logikai diszjunktságot nem bizonyít. |
| [DistinctRowNumberRewriteRule][rw-DistinctRowNumberRewriteRule] / `DISTINCT_ROW_NUMBER_REWRITE` | **Alternatíva:** az eredeti kimenetet MATERIALIZED CTE-be helyezi, minden kimeneti oszlop szerint `row_number`, majd első sorok kiválasztása. | Explicit, feloldható kimeneti nevek; csillaghoz teljes metaadat. DISTINCT ON, ismeretlen/volatilis függvény kizárt. A rendezést és LIMIT/OFFSET/FETCH-et a duplikációszűrés után állítja vissza. PostgreSQL 12+ szintaxis, gyorsulás nem következik az alakból. |

A kapcsolati szabályok közös [RelationalRewriteRule.Table][relational-base] ellenőrzése egyértelmű, egyszerű fizikai táblát követel. Nézet, partíciós szülő, leszármazottal rendelkező tábla és RLS nem kerül a közös bizonyításba. A kulcspárok típusa beépített int2/int4/int8/uuid, az összehasonlított típusoknak azonosnak kell lenniük. Egyediséghez nem elég bármilyen UNIQUE név: a kód validált, nem halasztható elsődleges kulcsot, nem NULL kulcsoszlopokat és használható, nem részleges, alapértelmezett operátorosztályú B-tree elsődleges indexet ellenőriz.

### Aggregálás, rendezés és CTE

| Osztály / azonosító | Támogatott változtatás | Típuskorlát, védelem és kihagyott eset |
|---|---|---|
| [HavingGroupKeyRewriteRule][rw-HavingGroupKeyRewriteRule] / `HAVING_GROUP_KEY_REWRITE` | Közvetlen csoportkulcs konstans összehasonlítását HAVING-ből WHERE-be mozgatja. | Egyszerű GROUP BY oszlopok, önálló vagy AND-tag, ismert aggregátumok. A többi HAVING és az eredeti WHERE megmarad. OR, ROLLUP/CUBE/GROUPING SETS, további allekérdezés nem támogatott. Az aggregálás elhagyásával elrejthető hiba külön előfeltétel marad. |
| [AggregateFilterRewriteRule][rw-AggregateFilterRewriteRule] / `AGGREGATE_FILTER_REWRITE` | `SUM(CASE WHEN ... THEN x ELSE NULL END)` → `SUM(x) FILTER (WHERE ...)`. | COUNT/SUM/AVG/MIN/MAX/BOOL_AND/BOOL_OR; egy CASE-ág, NULL ELSE, közvetlen oszlop vagy egész érték. Nincs meglévő FILTER, ablak, aggregátumon belüli rendezés vagy variadikus alak. Feltételbe ágyazott függvényt/allekérdezést kizár. |
| [CountConstantRewriteRule][rw-CountConstantRewriteRule] / `COUNT_CONSTANT_REWRITE` | `COUNT(1)` → `COUNT(*)`. | Nem NULL egész literál, nem DISTINCT, rendezett, WITHIN GROUP vagy variadikus aggregátum. Meglévő FILTER és ablak megmarad. NULL argumentumot nem cserél csillagra. |
| [RedundantGroupByRewriteRule][rw-RedundantGroupByRewriteRule] / `REDUNDANT_GROUP_BY_REWRITE` | Teljes elsődleges kulcs mellől fölösleges GROUP BY oszlopok elhagyása. | Egy fizikai tábla, közvetlen csoportosító oszlopok, igazolt elsődleges kulcs. GROUPING függvény és összetett csoportosítás nincs támogatva. A SELECT-lista változatlan. |
| [GroupedDistinctRewriteRule][rw-GroupedDistinctRewriteRule] / `GROUPED_DISTINCT_REWRITE` | Teljes csoportkulcsot megjelenítő csoportosított kimenet DISTINCT-jét törli. | Minden kulcs közvetlenül szerepel a kimenetben; ismert aggregátumok. Sorokat sokszorozó/ismeretlen függvény, ablak és allekérdezés kizárt. Nem adatbázis-kulcs, hanem a GROUP BY szerkezete igazolja az egyediséget. |
| [InnerOrderByRewriteRule][rw-InnerOrderByRewriteRule] / `INNER_ORDER_BY_REWRITE` | Külső COUNT/MIN/MAX által nem használt közvetlen belső ORDER BY eltávolítása. | Nincs külső szűrés/csoportosítás, és belül nincs LIMIT/OFFSET, DISTINCT, ablak, függvény vagy allekérdezés. SUM/AVG esetén a lebegőpontos sorrendhatás miatt nem alkalmazza. |
| [DuplicateOrderByRewriteRule][rw-DuplicateOrderByRewriteRule] / `DUPLICATE_ORDER_BY_REWRITE` | Ugyanannak a közvetlen oszlopnak későbbi ORDER BY előfordulásait törli. | Az első előfordulás határozza meg a rendezést. Összetett kifejezések és egyéni USING operátorok nem támogatottak. |
| [CteInliningRewriteRule][rw-CteInliningRewriteRule] / `CTE_INLINING_REWRITE` | **Alternatíva:** explicit MATERIALIZED CTE → NOT MATERIALIZED. | Nem rekurzív, egyszerű CTE; nincs függvény, allekérdezés, általános cast, aritmetika, lapozás, DISTINCT vagy ablak. PostgreSQL 12+. Az ismételt hivatkozás több munkát is okozhat, ezért külön mérendő. |
| [PreAggregateJoinRewriteRule][rw-PreAggregateJoinRewriteRule] / `PREAGGREGATE_JOIN_REWRITE` | **Alternatíva:** gyermekoldali aggregálás a szülővel való JOIN elé kerül. | Egyszerű INNER JOIN, a bal teljes elsődleges kulcsa GROUP BY és kapcsolási kulcs is; nincs külön szűrés, HAVING, rendezés vagy lapozás. Pontos numerikus aggregátumok/COUNT. Az aggregátum változatlanul kerül át; nincs SUM(SUM), lebegőpontos újracsoportosítás. |
| [ScalarAggregateJoinRewriteRule][rw-ScalarAggregateJoinRewriteRule] / `SCALAR_AGGREGATE_JOIN_REWRITE` | **Alternatíva:** azonos gyermekforrás korrelált aggregátumait egy csoportosított LEFT JOIN adja. | Egyszerű szülőlekérdezés külön szűrés nélkül, támogatott azonos kulcspárok és aggregátumok. A hiányzó COUNT 0::int8 pótlást kap; SUM/AVG hiányzó eredménye NULL marad. Eltérő gyermekforrást nem von össze találgatással. |

## 5. Kísérleti választások és futtatás előtti ellenőrzés

Az [ExperimentalRewriteService][experimental] nem az előbbi automatikus szabálylánc része. A `Discover` külön másolatokon nézi meg, milyen választások lehetségesek; a `Create` a kért választásokat egy AST-n egymás után alkalmazza.

Négy választást kezel: külső DISTINCT elhagyása, LOWER/UPPER eltávolítása, LIKE kezdő `%` elhagyása, valamint a külső csillagkimenet helyett megadott oszloplista. Ezek módosíthatják az eredményt. Az oszloplistát a `ReadColumns` SELECT-ként parzolja, majd a `IsColumnList` csak egyszerű, alias nélküli oszlophivatkozásokat enged. A belső csillagokra a `NestedWildcardAdvice` tanácsot ad, de nem írja át őket.

Ha egy kiválasztott művelet már nem talál alkalmazható helyet, a `Create` nem ad vissza részleges eredményt. Az esetleges automatikus alapnak ugyanahhoz az eredeti SQL-hez kell tartoznia. A javaslat `IsExperimental` jelzője a további rétegek számára is megmarad.

A [SqlRewriteComparisonService.CheckSuggestionMetadataAsync][comparison] futtatás előtt ellenőriz. Összevont változatnál a `CheckCombinedAsync` lépésről lépésre ellenőrzi a láncot, és újragenerálja az adott szabály eredményét. Kapcsolati szabálynál a `RelationalRewritePreflight.CheckAsync` friss metaadatból igazolja újra a javaslatot. Típusfüggő predikátumnál a [RewriteMetadataEvaluator.Evaluate][metadata-evaluator] értékeli az érintett oszlop típusát.

A típusellenőrzés nem igazolja a teljes értéktartományt, túlcsordulásmentességet vagy kollációt. `date_trunc` és `to_char` szabálynál az ismeretlen/nem megfelelő timestamp típus kifejezetten blokkoló. Más ismeretlen típusfeltétel `Unknown` állapotot is eredményezhet; az „ismeretlen” nem azonos a „teljesült” állapottal. A konkrét végrehajtási döntést a visszaadott `RewriteMetadataCheck.BlocksExecution` és a hívó folyamat kezeli.

## 6. Hibakeresési útvonalak

Visual Studióban Debug konfigurációban indítsd az alkalmazást, vagy a megadott xUnit tesztre válaszd a **Debug Test** műveletet. F10-zel a saját kód lépéseit követheted; F11-gyel a megnevezett saját segédbe lépj. A generált protobuf osztályok és a külső parser belsejébe első körben nem szükséges belépni. Iterátoros `Suggest` esetén a töréspont a felsoroláskor aktiválódik, nem feltétlenül a metódus első meghívásakor.

### 6.1. Egyszerű IN: a legrövidebb teljes átírás

Bemenet:

```sql
SELECT o.order_id
FROM szakdoga_lab.orders o
WHERE o.order_status IN ('completed');
```

Várható változtatás: `o.order_status = 'completed'`. Ehhez a formai szabályhoz nincs szükség adatbáziskulcsra. A teljes online méréshez természetesen létező tábla és megfelelő kapcsolat kell; önmagában a szabály tesztje adatbázis nélkül is követhető.

| Sorrend | Töréspont | Mit nézz? |
|---|---|---|
| 1 | `PostgreSqlQueryService.ParseSummary` | `sql`, parse-eredmény, `Statements[0].TextStart/TextLength`. Pontosan a kijelölt utasítás kerül-e tovább? |
| 2 | `PredicateSimplificationCollector.CollectNode` | A csomópont IN kifejezés-e; az előfordulás bekerül-e az összefoglalóba? Ez még csak a magyarázat bemenete. |
| 3 | `SqlRewriteService.SuggestCombined` | `current`, `steps`, `visited`. Kezdetben az eredeti SQL és üres lépéssor látható. |
| 4 | `PredicateRewriteRule.Candidates` | Feltételes töréspont: `RuleId == "SINGLETON_IN_REWRITE"`. `scopeIndex`, `i`, `predicate`, `requirement`. Ennél a szabálynál a típusigény hiánya rendben van. |
| 5 | `SingletonInRewriteRule.Rewrite` | A lista elemszáma 1; `expression.Name` az IN/NOT IN operátort hordozza. A visszatérő `Node` már összehasonlítás. |
| 6 | `PredicateRewriteRule.Candidates` a `Parser.Deparse` után | `deparsed.Value`, `replacement`; az eredeti parse-fa ne változzon meg. |
| 7 | Vissza `SqlRewriteService.SuggestCombined` | `next.RuleId`, `next.SuggestedSql`; az új körben ne készüljön újabb azonos lépés. |
| 8 | Online felületen `QuickOptimizationViewModel.PublishRewriteSuggestions` | A kártyának a létrejött javaslatot kell megkapnia; itt még nincs bizonyított gyorsulás. |

Negatív próba: `IN ('completed','pending')` esetén a `SingletonInRewriteRule` nem ír át. `IN (NULL)` esetén `= NULL` marad a jelentést megőrző eredmény, nem `IS NULL`. Többlépéses próba: `IN (1,1)` előbb ismétléseltávolítást, majd egyelemű egyszerűsítést kaphat. Kapcsolódó tesztek: [ListAndCountingRewriteTests][test-list], [CombinedSqlRewriteTests][test-combined].

### 6.2. Dátum: alakfelismerés és típusigény külön

Bemenet:

```sql
SELECT o.order_id
FROM szakdoga_lab.orders o
WHERE o.order_date::date = DATE '2025-04-17';
```

Várható feltétel:

```sql
o.order_date >= DATE '2025-04-17'
AND o.order_date < DATE '2025-04-18'
```

Töréspontok és megfigyelés:

1. `PredicateRewriteRule.Candidates`: `RuleId == "DATE_CAST_RANGE_REWRITE"`. Nézd meg, hogy a `predicate` valóban a dátumcast összehasonlítása, nem az egész SELECT.
2. `RewriteColumnResolver.Resolve`: a `Column` a `szakdoga_lab.orders.order_date` oszlopra mutasson, a `Type` `DateTimestampOrTimestampTz` legyen. Ez igény, még nem a katalógus válasza.
3. `DateCastRangeRewriteRule.BuildRange`, majd `TryBound`: literálnál a `Lower` az adott nap, `Upper` a következő nap. BETWEEN esetén az utolsó nap utáni nap a felső kizáró határ.
4. `DatePredicate.Range`: az `op` dönti el, melyik határ és összehasonlítás kell. Próbáld meg a fordított `DATE '2025-04-17' < o.order_date::date` alakot is; az irány megfordul.
5. `SqlRewriteComparisonService.CheckSingleAsync`, majd `RewriteMetadataEvaluator.Evaluate`: itt jelenik meg a tényleges oszlopmetaadat. A típust, domaint és `Status` értéket figyeld.

Paraméteres próba szabálytesztben: `order_date::date = $1::date`. A `TryBound` közvetlen `$1::date` és következő nap kifejezést készít. A `$1` típusjelölés nélkül nem támogatott. Rutinból érkezve a típusos helyőrzőt a rutin-előkészítés adja, ezért a felhasználó `p_day` nevét nem ezen a szinten kell keresni.

Éves próba: `EXTRACT(year FROM order_date) = $1::integer`. Töréspont: `YearRangeRewriteRule.BuildRange`; figyeld a `parameter`, `yearValue`, `lower`, `upper` értékeket. Normál új javaslatnál `legacy == false`, ezért nem készül GREATEST/LEAST vagy CASE burkolat. A 0/9999 év nem tartozik az egyszerű paraméteres változat vállalt tartományába.

Eltérő dátumszabály próbája: `date_trunc('month', order_date) = $1::timestamp`. Itt a `DateTruncRangeRewriteRule.Rewrite` szándékosan CASE-t készít az időszakhoz illeszkedés ellenőrzésére. A kétféle paraméteres viselkedést ne tekintsd ugyanannak a kódútnak. Kapcsolódó tesztek: [ParameterizedDateRewriteTests][test-parameter-date], [DateTruncRewriteTests][test-date-trunc], [FormattedDateRewriteTests][test-format-date].

### 6.3. Metaadatos JOIN → EXISTS

Használd a [RelationalRewriteTests.SupportedCases_CreateSeparateSqlAndReparse][test-relational] tesztet Debug Test módban; a `DISTINCT_JOIN_EXISTS_REWRITE` paraméterezett esetet válaszd. Így az előfeltételekhez szükséges metaadatot a teszt `Table` segédje adja, nem kell hozzá valódi adatbázist módosítani.

Bemenet:

```sql
SELECT DISTINCT c.id, c.name
FROM lab.customers c
JOIN lab.orders o ON o.customer_id = c.id;
```

A támogatott metaadatok mellett a lényegi kimenet:

```sql
SELECT c.id, c.name
FROM lab.customers c
WHERE EXISTS (
    SELECT 1 FROM lab.orders o
    WHERE o.customer_id = c.id
);
```

| Töréspont | Mit kell látni? |
|---|---|
| `SqlRewriteRuleFactory.CreateDefault` | A `tables` tartalmazza mindkét táblát; metaadat nélkül ez a szabály szándékosan nem ad javaslatot. |
| `RelationalRewriteRule.Suggest` | Feltételes töréspont: `RuleId == "DISTINCT_JOIN_EXISTS_REWRITE"`. `_tables`, a feloldott táblanevek és a jelölt SELECT-szint ellenőrizhető. |
| `DistinctJoinExistsRewriteRule.Rewrite` | A DISTINCT egyszerű; a bal kimenet, a JOIN és a megmaradó szűrés a támogatott alakú. |
| `RelationalRewriteRule.Join` és `EqualityColumns` | A két alias különbözik, a kapcsolati oszlopok ugyanahhoz a két táblához tartoznak és azonos támogatott típusúak. |
| `UniqueProjection`, `IsProjectedPrimaryKey`, `IsPrimaryKeyIndex` | A `c.id` teljes, nem halasztható és validált elsődleges kulcs; a hozzá tartozó index használható. A kulcs tesztbeli indexneve és oszlopai egyeznek. |
| `ReplaceJoin` és `Exists` | A külső FROM-ban a bal tábla marad; a jobb tábla korrelált EXISTS-be kerül, a DISTINCT törlődik. |
| Online esetben `RelationalRewritePreflight.CheckAsync` | A futtatás előtt frissen betöltött metaadatból is ugyanaz a javaslat állítható elő. |

Negatív próba: a teszt metaadatában tedd a kulcsot halaszthatóvá vagy az indexet érvénytelenné egy ideiglenes debuggeres értékmódosítással/elkülönített próbában. Ekkor nincs javaslat. Ne kapcsold ki a guardot azért, hogy az átírás megjelenjen: a töréspont éppen azt mutatja meg, melyik előfeltétel hiányzik.

NOT IN külön próba: a teszt `NotIn_RequiresBothSidesNotNull` eseteinél a `NotInExistsRewriteRule.Rewrite` a nullázhatóság miatt áll meg. Mindkét összehasonlított oldal `IsNullable == false` állapota kell; `null` itt ismeretlen metaadatot jelent, nem NOT NULL-t.

### 6.4. Összetett SQL: hatókör, alias és több lépés

Bemenet, amelyhez az AST-szintű javaslat metaadat nélkül is megvizsgálható:

```sql
SELECT a.id
FROM lab.a a
WHERE a.id IN (1, 1)
  AND EXISTS (
      SELECT 1 FROM lab.b a
      WHERE a.x + 1 > 10
  );
```

A belső `a` alias a `lab.b` táblát jelöli; nem a külső `lab.a` rövid neve. A várható eredményben a külső lista `a.id = 1`, a belső feltétel `a.x > 9`. Az aritmetikai lépés metaadatigénye a **lab.b.x** oszlophoz tartozik. A pontos lépésszámot az összes többi alkalmazható szabály is befolyásolhatja.

1. `RewriteAst.QueryScopes`: nézd meg a külső és belső `SelectStmt` elemeket.
2. `PredicateRewriteRule.Candidates`: `scopeIndex` és `i` alapján különül el a jelölt. A belső predikátum nem a külső tábla névterében oldódik fel.
3. `RewriteColumnResolver.Resolve`: az aritmetikai jelöltnél a helyi `FROM lab.b a` dönt. Nézd meg a látható fizikai relációkat és az eltakart aliasokat.
4. `SqlRewriteService.SuggestCombined`: minden sikeres lépés után a teljes `current` SQL-t újravizsgálja. A `steps` sorrendje a regisztráció és az aktuális első jelölt eredménye.
5. Az eredményen ismét futtatott `SuggestCombined` ne állítson elő ugyanilyen automatikus láncot újra; a meglévő teszt ezt is ellenőrzi.

Próbáld meg a belső feltételt `WHERE outer_alias.x + 1 > 10` alakra változtatni úgy, hogy csak a külső táblának van ilyen aliasa: a típusfüggő szabály nem rendeli hallgatólagosan a belső helyi táblához. Több közvetlen tábla mellett a minősítetlen `x + 1 > 10` szintén kihagyható.

A [ComplexSqlRewriteTests][test-complex] `AffectedColumn_IsResolvedInItsOwnScope` és `AmbiguousCorrelatedAndCteReferences_AreNotGuessed` esetei ezt külön követhetővé teszik. Az `UploadedFourExamples_ComposeChangesInJoinsAndSubqueries` a [complex-rewrites.sql][complex-examples] négy példáján több szabály egymásra épülését vizsgálja. JOIN ON és belső HAVING bejárását a `JoinOnAndNestedHaving_AreVisited` tesztben követheted.

### 6.5. Ha nem készül javaslat

Ne rögtön a felületi kártyát vizsgáld. A következő sorrend gyorsabban elkülöníti az okot:

| Megállási hely | Valószínű ok | Ellenőrzendő adat |
|---|---|---|
| `PostgreSqlQueryParser.Parse` | Érvénytelen szintaxis vagy bemeneti karakter | A `FormatException` üzenete és az eredeti SQL. |
| `SuggestCombinedStatement` | Nem megfelelő utasítástartomány | `TextStart`, `TextLength`, kiemelt SQL. |
| `RewriteAst.QueryScopes` | Adatmódosító CTE, INTO vagy zárolás | `SelectStmt.IntoClause`, `LockingClause`, a CTE utasítástípusa. |
| `RewriteColumnResolver.Resolve` | Nem egyértelmű oszlop vagy nem támogatott hatókör | Aliasok, fizikai táblák, CTE-nevek, oszlophivatkozások száma. |
| Konkrét `Rewrite` null/false eredménye | A szabály szűkebb alakot támogat | A közvetlenül előtte lévő guard feltételei; a táblázat kihagyott esetei. |
| `RelationalRewriteRule.Table` vagy kulcsvizsgálat | Hiányos vagy nem megfelelő metaadat | Séma, táblafajta, RLS, leszármazottak, nullázhatóság, kulcs/index. |
| `Parser.Deparse` vagy újraparzolás | A módosított AST nem alakítható vissza | `Error`, a generált SQL, az átírt csomópont. |
| `CheckSuggestionMetadataAsync` | A javaslat már nem igazolható vagy típusa nem támogatott | `Status`, `Description`, `BlocksExecution`; az újragenerált SQL. |
| Felületi közzététel előtti ellenőrzés | Közben megváltozott SQL/kapcsolat vagy megszakítás | A viewmodel verziói és tokenje; a régi eredmény szándékosan nem írhatja felül az újat. |

Mérés közben ne várd el a teljesítményadatok stabilitását töréspontok mellett. Előbb kövesd végig a javaslat és a feltételek létrejöttét, majd külön, töréspont nélkül mérj. Az SQL-szabályok hibakeresése és a két lekérdezés futásidejének összehasonlítása két külön feladat.

[collector-factory]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Collectors/SqlAstCollectorFactory.cs
[collector-base]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Collectors/CollectorBase.cs
[collectors]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Collectors
[analysis-service]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Core/Analysis/SqlAnalysisService.cs
[catalog]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Core/Analysis/RuleCatalog.cs
[classification]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Core/Analysis/RuleCatalog.Classification.cs
[rewrite-service]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Core/Analysis/SqlRewriteService.cs
[rewrite-factory]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/SqlRewriteRuleFactory.cs
[query-service]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PostgreSqlQueryService.cs
[parser]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Parsers/PostgreSqlQueryParser.cs
[quick-vm]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.cs
[offline-vm]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/OfflineAnalysisViewModel.cs
[preparation]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/MetadataRewritePreparationService.cs
[routine-planner]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/RoutineOptimizationPlanner.cs
[predicate-base]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/PredicateRewriteRule.cs
[structural-base]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/StructuralRewriteRule.cs
[relational-base]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/RelationalRewriteRule.cs
[ast-helper]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/RewriteAst.cs
[column-resolver]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/RewriteColumnResolver.cs
[experimental]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/ExperimentalRewriteService.cs
[comparison]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/SqlRewriteComparisonService.cs
[metadata-evaluator]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Core/Analysis/RewriteMetadataEvaluator.cs
[complex-examples]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/TestData/complex-rewrites.sql
[test-list]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/ListAndCountingRewriteTests.cs
[test-combined]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/CombinedSqlRewriteTests.cs
[test-parameter-date]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/ParameterizedDateRewriteTests.cs
[test-date-trunc]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/DateTruncRewriteTests.cs
[test-format-date]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/FormattedDateRewriteTests.cs
[test-relational]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RelationalRewriteTests.cs
[test-complex]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/ComplexSqlRewriteTests.cs
[rw-AggregateFilterRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/AggregateFilterRewriteRule.cs
[rw-AndToNotInRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/AndToNotInRewriteRule.cs
[rw-ArithmeticEqualityRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/ArithmeticEqualityRewriteRule.cs
[rw-BooleanCaseRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/BooleanCaseRewriteRule.cs
[rw-CoalesceFilterRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/CoalesceFilterRewriteRule.cs
[rw-CountConstantRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/CountConstantRewriteRule.cs
[rw-CountExistenceRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/CountExistenceRewriteRule.cs
[rw-CteInliningRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/CteInliningRewriteRule.cs
[rw-DateCastRangeRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/DateCastRangeRewriteRule.cs
[rw-DateTruncRangeRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/DateTruncRangeRewriteRule.cs
[rw-DistinctJoinExistsRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/DistinctJoinExistsRewriteRule.cs
[rw-DistinctRowNumberRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/DistinctRowNumberRewriteRule.cs
[rw-DuplicateInRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/DuplicateInRewriteRule.cs
[rw-DuplicateOrderByRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/DuplicateOrderByRewriteRule.cs
[rw-ExistsSimplificationRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/ExistsSimplificationRewriteRule.cs
[rw-FormattedDateRangeRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/FormattedDateRangeRewriteRule.cs
[rw-GroupedDistinctRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/GroupedDistinctRewriteRule.cs
[rw-HavingGroupKeyRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/HavingGroupKeyRewriteRule.cs
[rw-InnerOrderByRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/InnerOrderByRewriteRule.cs
[rw-LeftJoinAntiRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/LeftJoinAntiRewriteRule.cs
[rw-LeftJoinInnerRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/LeftJoinInnerRewriteRule.cs
[rw-LikeLiteralRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/LikeLiteralRewriteRule.cs
[rw-MergeInRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/MergeInRewriteRule.cs
[rw-NotInExistsRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/NotInExistsRewriteRule.cs
[rw-OrToInRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/OrToInRewriteRule.cs
[rw-PreAggregateJoinRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/PreAggregateJoinRewriteRule.cs
[rw-RedundantDistinctRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/RedundantDistinctRewriteRule.cs
[rw-RedundantGroupByRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/RedundantGroupByRewriteRule.cs
[rw-ScalarAggregateJoinRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/ScalarAggregateJoinRewriteRule.cs
[rw-SingletonInRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/SingletonInRewriteRule.cs
[rw-UnionAllRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/UnionAllRewriteRule.cs
[rw-YearRangeRewriteRule]: ../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/YearRangeRewriteRule.cs
