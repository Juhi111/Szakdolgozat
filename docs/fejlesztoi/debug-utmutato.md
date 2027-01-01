# Hibakeresési útmutató: mit indíts, hol állítsd meg, mit figyelj?

Az útmutató a [működési leírás](program-mukodese.md) folyamatait követi. A cél nem az, hogy minden metódusban megállj, hanem hogy lásd, hol alakul át a bemenet, hol születik döntés, és hol kerül az eredmény a felületre. Ha egy határon már hibás az adat, az előző szakaszt kell részletesebben vizsgálni.

## 1. Előkészület Visual Studióban

1. Nyisd meg a `SqlPlanVisualizer/SqlPlanVisualizer.sln` megoldást Windows alatt, .NET 8 SDK-val és WPF-fejlesztési támogatással.
2. Induló projekt: `SqlPlanVisualizer.Desktop`. Konfiguráció: `Debug`. Az ablak neve `OptimizationPreviewWindow`.
3. Nyisd meg a **Debug → Windows → Breakpoints**, **Locals**, **Watch** és **Call Stack** ablakokat.
4. A lent megadott metódus első végrehajtható sorára tegyél töréspontot. A `public ...` fejléc vagy a komment önmagában nem végrehajtható sor. Funkciótöréspontnál használhatsz teljes nevet, például `SqlPlanVisualizer.Infrastructure.PostgreSql.RoutineOptimizationService.TestAsync`.
5. Indítás/folytatás: **F5**. Következő sor: **F10**. Belépés a hívott metódusba: **F11**. Kilépés az aktuális metódusból: **Shift+F11**. Töréspont ki/be: **F9**.

Az `await` utáni sor nem feltétlenül következik azonnal. Egy újabb töréspontot tegyél közvetlenül utána, és figyeld a **Call Stack** aszinkron hívási láncát. A compiler által generált `MoveNext` nevű keret a metódus aszinkron állapotgépének része; a saját `.cs` fájlban keresd a metódust.

Mérés közben a debugger megállítása nem állítja meg a PostgreSQL-t, és az időkorlátok is lejárhatnak. Hosszabb vizsgálathoz inkább a parancs elküldése elé vagy az eredmény visszaérkezése után tegyél töréspontot. Teljesítményt külön, megállítás nélküli futással értékelj. A Watch ablakban változókat és egyszerű tulajdonságokat nézz; ne indíts új adatbázisműveletet metóduskiértékeléssel.

## 2. Kicsi, ismételhető tesztadat

A csak parserrel dolgozó tesztekhez nem kell adatbázis. A teljes felületi SQL- és rutinfolyamathoz az alábbi, külön fejlesztői adatbázisban létrehozott minta használható. A `spv_debug` sémanév legyen szabad; a szkript szándékosan nem ír felül meglévő objektumokat. Egyszer futtasd le pgAdminban vagy más SQL-kliensben:

```sql
CREATE SCHEMA spv_debug;

CREATE TABLE spv_debug.orders (
    id integer PRIMARY KEY,
    created_at timestamp NOT NULL,
    state text NOT NULL,
    note text NOT NULL
);

INSERT INTO spv_debug.orders (id, created_at, state, note)
SELECT n,
       timestamp '2025-01-01 08:00:00' + (n % 3) * interval '1 day',
       CASE WHEN n % 2 = 0 THEN 'paid' ELSE 'new' END,
       'debug order ' || n::text
FROM generate_series(1, 200) AS g(n);

CREATE INDEX orders_created_at_idx ON spv_debug.orders (created_at);
ANALYZE spv_debug.orders;

CREATE FUNCTION spv_debug.fn_orders(p_day date)
RETURNS TABLE (id integer, note text)
LANGUAGE sql STABLE
AS $$
    SELECT o.id, o.note
    FROM spv_debug.orders o
    WHERE o.created_at::date = p_day
      AND o.state IN ('paid')
    ORDER BY o.id
$$;
```

Az alkalmazás kapcsolati beállításában ezt az adatbázist és a `spv_debug` sémát válaszd. A minta kicsi: nem várunk látványos gyorsulást vagy kötelező indexhasználatot. A cél a híváslánc, az eredményegyezés és a menthetőség ellenőrzése.

## 3. Indulás és a parancsok bekötése

| Töréspont | Mit nézz? | Mit kell látnod? |
| --- | --- | --- |
| `App.App` | A naplózási események bekötése | Az alkalmazás induláskor egyszer végigmegy rajta |
| `OptimizationPreviewWindow.OptimizationPreviewWindow` | `InitializeComponent()` után a vezérlők; később `DataContext` | A fő nézetmodell lesz az ablak adatforrása |
| `OptimizationServiceFactory.Create` | `analysis`, `rewriteService`, `measurement`, `routines` | A ténylegesen használt szolgáltatáspéldányok |
| `QuickOptimizationViewModel` konstruktor | `OptimizeCommand`, `RoutineBatch`, `Offline`, `History` | A parancsok és alnézetmodellek létrejönnek |

Ha egy gombra kattintva semmi sem történik, először a XAML `Command` vagy `Click` kötését keresd meg. Nézd meg a gomb `DataContext` értékét és a kapcsolódó `Can...` tulajdonságot. Sokszor nem a szolgáltatás hibás: a gomb másik kártyanézetmodellből olvassa a parancsot, vagy a munkamenet éppen foglalt.

Forrás: [főablak](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/OptimizationPreview/OptimizationPreviewWindow.xaml.cs), [fő nézetmodell](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.cs), [Desktop hívásláncok](desktop-folyamatok.md).

## 4. Egy egyszerű SQL-átírás végigkövetése

Az SQL és rutin fülön add meg:

```sql
SELECT o.id, o.note
FROM spv_debug.orders o
WHERE o.id IN (2)
ORDER BY o.id;
```

Válaszd a **Csak SQL-javaslatok** műveletet. Itt az `IN (2)` → `= 2` a vizsgált változás. A SELECT még nem fut le mérésként.

| Sorrend és töréspont | Fontos változók | Elvárt megfigyelés |
| --- | --- | --- |
| 1. `QuickOptimizationViewModel.AnalyzeSqlCoreAsync` | `sql`, `_sqlVersion`, `connectionVersion` | A kattintáskori SQL és kapcsolat pillanatképe |
| 2. `AnalysisWorkflowService.AnalyzeSqlAsync` | `summary`, `findings` | Érvényes feldolgozás és statikus megállapítások |
| 3. `PostgreSqlQueryService.ParseSummary` | `result.Stmts`, `statementSummary`, `entry` | Egy SELECT; a collectorok ugyanannak az AST-nek a csomópontjait kapják |
| 4. `PredicateSimplificationCollector.CollectNode` | `message`, `kind`, `summary.PredicateSimplifications` | `SingletonIn` előfordulás a WHERE-ben |
| 5. `SingletonInRule.Analyze` | `statement.PredicateSimplifications` | Megfigyelés keletkezik; itt nem módosul az SQL |
| 6. `MetadataRewritePreparationService.SuggestAsync` | `document`, `statement` és a metaadat-pillanatkép | A valódi táblára vonatkozó információk eljutnak a megfelelő szabályokhoz |
| 7. `SqlRewriteService.SuggestCombinedStatement` és `SuggestCombined` | Az aktuális SQL, kiválasztott javaslat és részlépések | Az első alkalmazható módosítás után az új SQL-en folytatódik a keresés |
| 8. `SingletonInRewriteRule.Rewrite` | A vizsgált AST-csomópont és a csere | Az egyelemű lista egyenlőségre változik |
| 9. `QuickOptimizationViewModel.PublishRewriteSuggestions` | `suggestions`, `SuggestionCards` | A javaslatból megjeleníthető kártya lesz |

A 8. pontban a `Rewrite(Node predicate)` metódus a [szabály forrásában](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Rewriting/SingletonInRewriteRule.cs) található; a szülő `PredicateRewriteRule` végzi a közös bejárást és az új SQL előállítását. Ha egy foreach sokszor áll meg, feltételes töréspontot használj a konkrét csomóponttípusra, vagy csak a találat hozzáadásánál állj meg.

Ezután próbáld ki hibás bemenettel: `SELECT FROM`. A `ParseSummary` sikertelen összefoglalót ad, a nézetmodell hibaüzenetet jelenít meg, és nem készül mérhető kártya. Próbálj két utasítást is: `SELECT 1; SELECT 2;`. A parser feldolgozhatja mindkettőt, de az élő átírási felület egyetlen utasítást kér.

Adatbázis nélküli, rövid belépéshez a [ListAndCountingRewriteTests](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/ListAndCountingRewriteTests.cs) vagy a [PredicateAndExistenceRewriteTests](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/PredicateAndExistenceRewriteTests.cs) megfelelő esetét indítsd **Debug Test** paranccsal. Így a parser/átíró közvetlenül vizsgálható a WPF-réteg nélkül.

## 5. A két SQL eredményének összehasonlítása

Az előző javaslat kártyáján indíts ellenőrzést és mérést. A mintában mindkét változat egy sort ad: az `id = 2` rekordot.

| Töréspont | Mit figyelj? | Elvárt állapot |
| --- | --- | --- |
| `QuickOptimizationViewModel.MeasureCoreAsync` | `card.Suggestion`, `sqlVersion`, `connectionVersion`, `token` | Az aktuális kártyához tartozó kérés indul |
| `QuickOptimizationMeasurementService.MeasureAsync` | Eredeti SQL, becsült terv és `origin` | A mérés valós adatbázisforráshoz kapcsolódik |
| `SqlRewriteComparisonService.CompareAsync` | Forrás- és metaadatellenőrzés eredménye | A javaslat még az aktuális környezetben is alkalmazható |
| `PostgreSqlRewriteExecutionService.RunMeasuredAsync` | `original`, `suggested`, `_strictRoutineReads` | Két normalizált SELECT; normál SQL-mérésnél a szigorú rutinvédelem hamis |
| `CheckResultsAsync`, az oszlopok beolvasása után | `before`, `after` | A név és típus-OID szerinti oszloplisták egyeznek |
| `CheckResultsAsync`, a parancs létrehozása előtt | `sql` | Két MATERIALIZED CTE és mindkét irányú EXCEPT ALL |
| `RunMeasuredAsync`, a `check` visszaérkezése után | `check.Status`, `OriginalRows`, `SuggestedRows` | `MatchingRows`, 1 és 1 |

Az összehasonlító SQL-t a Locals/Watch szövegnézetében olvasd el. A véletlenszerű CTE-nevek miatt a pontos név minden futásnál más, de a szerkezet ugyanaz. A sorok sorrendje nem része ennek az ellenőrzésnek; a sorok ismétlődése igen.

Hibás/eltérő eredmény, üres eredmény és nem összehasonlítható típus követésére a [RewriteExecutionTests](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RewriteExecutionTests.cs) célzott esetei alkalmasabbak, mint a javaslat kézi meghamisítása a felületen. Rutinmérésnél az eltérés még a bemelegítés előtt megállítja a futást; normál SQL-mérésnél lehetnek futásidők nem igazolt egyezés mellett is. Ez a `_strictRoutineReads` ágban látszik.

## 6. A mérési körök és a felület frissítése

1. A `RunMeasuredAsync` két bemelegítő `ReadPlanAsync()` hívásánál nézd meg a `diagnosticPhase` értékét. Ezekből még nem lesz `BenchmarkSample`.
2. A `for (int round = 1; ...)` ciklusban figyeld a `round` és `originalFirst` változókat. A két változat indítási sorrendje váltakozik.
3. A `samples.Add(...)` után ellenőrizd az eredeti/javasolt időt. A váltott futtatási sorrendtől függetlenül a minta helyes oldalára kell kerülniük.
4. A `QueryBenchmark` konstruktorában nézd meg a két rendezett idősorozatot és az `OriginalMedian`, `SuggestedMedian` értéket.
5. A mérőben a `beforeJson`/`afterJson` kiválasztása a saját mediánhoz legközelebbi mért tervet választja. Nem kitalált, „átlagolt” JSON készül.
6. Vissza a nézetmodellbe: a `card.Comparison = result` és `ViewComparison(result)` sorok előtt ellenőrizd az `IsCurrent()` feltételt.
7. `ViewComparison()` → `Plans.ShowComparison(...)` és `Diagnostics.Show(...)`: innen már a meglévő eredményt rendezi a felület. A tervfül megnyitása nem új mérés.

Kis mintatáblán elfogadható, ha nincs egyértelmű teljesítménykülönbség. A teszt akkor sikeres, ha az egyezés, a mintaszám, az oldalak és a megjelenített állapot helyes. Egyetlen gyorsabb kör önmagában nem bizonyít tartós gyorsulást.

## 7. Tervfa és megállapítások

Kattints a **Terv lekérése** gombra. A töréspontok sorrendje:

`FetchPlanCoreAsync` → `ExecutionPlanAnalysisService.FetchActualAsync` → `PostgreSqlExplainService.GetActualPlanAsync` → `PostgreSqlPlanService.ParsePlans` → `PlanAnalysisService.AnalyzePlans` → `QueryPlansViewModel.ShowAnalysis`.

Nézd meg a JSON-t, a `PlanNode.Children` gyűjteményt és az `AdditionalProperties` mezőket. A saját minta terve PostgreSQL-verziótól, statisztikától és költségbecsléstől függően eltérhet; nem követelmény egy meghatározott node-típus.

Egy konkrét megfigyelésnél az adott `...Rule.Analyze` metódusára tegyél töréspontot, például `SortSpillRule.Analyze`. Ha nincs találat, nézd meg a szabály küszöbértékeit és a hiányzó mérési mezőket. A null mérési adat nem azonos a nullával. Rajzolási problémánál `PlanGraph.Build` kimenetét és a `PlanGraphView` kijelölt csomópontját vizsgáld. A kártya, a részletes adatok és a megfigyelés ugyanahhoz a node-hoz tartozzon.

## 8. Rutin: keresés, előkészítés, teszt, mentés

### A. Keresés és előkészítés

A Rutinok fülön keress a `spv_debug` sémára és `fn_orders` névre. Jelöld ki a mintarutint, majd indítsd a kijelöltek előkészítését.

| Töréspont | Mit figyelj? |
| --- | --- |
| `RoutineBatchViewModel.ScanAsync` | `SchemaFilter`, `NameFilter`, majd `Candidates` |
| `PostgreSqlRoutineCatalogService.SearchAsync` | A katalóguskeresés paraméterei; itt még nincs teljes rutinfuttatás |
| `RoutineBatchViewModel.PrepareSelectedAsync` | Csak a kijelölt jelöltek kerülnek feldolgozásra |
| `PostgreSqlRoutineCatalogService.GetDefinitionAsync` | A szerverről érkező teljes definíció |
| `RoutineOptimizationService.PrepareAsync` | `source`, majd a kész terv `Parameters`, `Changes`, `CanTest`, `TestBlockReason` adatai |

A tervben a teljes definíció és a módosított SELECT-ek külön adatként szerepelnek. A javaslatban a dátumfeltétel és az egyelemű IN is módosulhat. Az eredeti paraméter a teljes rutinban maradjon meg; konkrét tesztdátum csak a mérésre előállított SQL-be kerülhet.

PL/pgSQL-forráspozíciók mélyebb követéséhez lásd az [adatbázis és rutinok](adatbazis-es-rutinok.md) fejezet parser-/visszaillesztési tábláit, illetve a [RoutineRewritePlanTests](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RoutineRewritePlanTests.cs) és [RoutineSelectContextTests](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RoutineSelectContextTests.cs) eseteit. Ékezetes szövegnél külön ellenőrizd a byte- és karakterpozíciók átváltását.

### B. Paraméterjavaslat és mérés

A `p_day` mezőhöz írd be az SQL-literált: `'2025-01-02'`. Vagy kérj tesztérték-javaslatot, és kövesd a `SuggestItemAsync` → `RoutineOptimizationService.SuggestTestCasesAsync` → `RoutineParameterSuggestionService` útvonalat. A mintában legyen valódi adatból származó, típushelyes érték; a javaslat önmagában még nem garantálja a teljes SELECT találatát.

A vizsgálatnál állj meg a `TestItemsAsync`, `TestOneAsync`, `RoutineOptimizationService.TestAsync`, végül a közös `RunMeasuredAsync` metódusban. Itt `_strictRoutineReads` igaz. Figyeld az eredeti és javasolt, már tesztértékkel kitöltött SQL-t, majd a jelentés `Cases`, `SqlNumber`, `ResultsMatch`, `Verified`, `Outcome` és `CanApply` értékeit.

A nem üres eset után próbálj `'2030-01-01'` dátumot. Mindkét SELECT nulla sort adhat, de ez az egyetlen teszt nem teszi menthetővé a rutint. Visszatérve találatot adó értékre új mérés szükséges. A mező átírása önmagában nem tarthatja érvényben a korábbi jelentést.

### C. Előnézet és tényleges mentés

Először nyisd meg a **Teljes rutinmódosítás előnézete** ablakot. A `RoutineDefinitionView` által mutatott definíciót hasonlítsd a `Plan.ReplacementDefinition` értékhez; a formázás/kiemelés megjelenítési feladat. A módosított SELECT egészének kell kiemelést kapnia.

Csak a fejlesztői mintarutinnál indíts mentést, és kövesd ezt a sorrendet:

| Töréspont | Döntési pont |
| --- | --- |
| `RoutineBatchViewModel.SaveSelectedAsync` | Melyik menthető rutin maradt kijelölve? |
| `SaveOneAsync` | A mentéshez átadott `report` még az aktuális elemhez tartozik-e? |
| `RoutineOptimizationService.ApplyAsync` | Azonos terv, definíció, kapcsolat és a szolgáltatás által nyilvántartott sikeres jelentés |
| `PostgreSqlRoutineUpdateService.ApplyAsync` | Aktuális definíció, OID, kanonikus rutinazonosság, tranzakció |
| A DDL parancs végrehajtása előtt | A kiküldött teljes definíció valóban a jó sémát és rutint célozza-e? |
| Visszaolvasás és `CommitAsync` környéke | A friss rutin ugyanahhoz az azonosítóhoz tartozik-e; sikerült-e a véglegesítés? |
| `SaveOneAsync` visszatérése | Az elem mentett állapotú, újból nem menthető a régi jelentéssel |

Mentés után pgAdminban kérd le újra a definíciót. A következő keresés már ezt a változatot látja; ezért az eredeti átírás ugyanúgy nem feltétlenül ajánlható fel újra. Ismételt teszthez a mintafüggvény eredeti törzsét a saját tesztadatbázisban állítsd vissza.

## 9. Megszakítás és közben megváltozott bemenet

Ezek a hibák nem mindig jönnek elő gyors lokális adatbázissal. A [RoutineBatchViewModelTests.Timing](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop.Tests/RoutineBatchViewModelTests.Timing.cs), [PreviewIntegrationTests.RoutinePlans](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop.Tests/PreviewIntegrationTests.RoutinePlans.cs) és [QuickOptimizationTests](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop.Tests/QuickOptimizationTests.cs) kontrollált késleltetésekkel követhetőbbek.

Figyeld a `_sqlVersion`, `_workspaceRevision`, `_navigationRevision`, a `DatabaseSession.Version` és az aktuális token értékét. A fő kérdés: a visszaérkező eredmény még ugyanahhoz a bemenethez tartozik-e? A nézetmodell `await` utáni közzétételi feltételeinél állj meg.

- SQL-módosítás vagy kapcsolatváltás után a régi mérés nem válhat az új SQL eredményévé.
- Másik fülre navigálás után a késői válasz nem kényszerítheti vissza a felhasználót a régi nézetbe.
- Megszakítás után a folyamatjelzés nem írhatja felül újra a lezárt állapotot.
- Tömeges mentés megszakításakor a korábban visszaigazolt mentések megmaradnak; a következő rutin nem indul el.

A szükséges állapotfeltételeket ne töröld azért, mert egy gyors futásban mindig igaznak látszanak. Éppen az `await` alatti időablak miatt vannak külön a művelet eleji ellenőrzéstől.

## 10. Offline SQL és terv együtt

Az alábbi SELECT-et mentsd `.sql` fájlba:

```sql
SELECT o.id, o.note
FROM spv_debug.orders o
WHERE o.created_at::date = DATE '2025-01-02'
  AND o.state IN ('paid')
ORDER BY o.id;
```

Ugyanerre a SELECT-re kérj `EXPLAIN (ANALYZE, BUFFERS, VERBOSE, FORMAT JSON)` eredményt, és a teljes JSON-t mentsd külön fájlba. Az SQL-fájlban csak a SELECT legyen, ne az EXPLAIN parancs. Így a két fájl valóban összetartozik; nem egy kézzel kitalált tervből következtetsz a mintára.

Az **Archív → Offline elemzés** nézetben töltsd be a JSON-t és az SQL-t, válaszd ki a párt, és erősítsd meg az összetartozást. Töréspont: `OfflineAnalysisViewModel.AnalyzeAsync`, majd `AnalysisWorkflowService.Combine`, `SqlRewriteService.SuggestCombinedStatement`, és a fő nézetmodell `InitializeOfflineAnalysis` metódusában bekötött megjelenítési callback.

Ellenőrizd: `PairConfirmed`, a kiválasztott SQL és terv, `IsOffline`, a javaslatok és a kártyák `SupportsMeasurement` értéke. Offline javaslat készülhet, de nem indulhat új élő mérés. JSON-only esetben ne keressen nem létező SQL-átírást. A SQL-fájl vagy a kijelölt terv megváltoztatása érvénytelenítse a régi pármegerősítést.

## 11. Előzmény, export, kapcsolat és beállítás

| Funkció és indítás | Első töréspontok | Mit ellenőrizz? |
| --- | --- | --- |
| Elemzés után előzménymentés | `QuickHistoryViewModel.RecordAnalysisAsync`, `AnalysisHistoryMapper.Map` | A megfelelő aktuális elemzés és a forrásmentési beállítás kerül-e a pillanatképbe? |
| Előzmény megnyitása | `QuickHistoryViewModel` megnyitási metódusa, a fő nézetmodell history callbackje | Archív eredmény nyílik meg, nem új adatbázisos mérés |
| SQL/JSON/PDF export | Az adott `...Export.cs` fájl parancskezelője, majd a fájl-/PDF-szolgáltatás | A kijelölt kártya/terv adatait menti-e; megszakított fájlválasztás nem készít fájlt |
| Kapcsolat tesztelése és használata | `DatabaseConnectionViewModel.TestConnectionAsync` / `UseConnectionAsync`, majd `CheckConnectionAsync` és `PostgreSqlConnectionService.TestConnectionAsync` | A teszt csak ellenőriz; a sikeres kapcsolat használata a `useConnection: true` ágon aktiválja a munkamenetet. |
| Beállítások módosítása és bezárás | `SettingsWindow_Loaded`, `SaveButton_Click` → `UserSettingsService.LoadAsync`/`SaveAsync` → `QuickHistoryViewModel.ReloadSettingsAsync` | A mentett érték és az ablak állapota egyezik-e; bezárt ablakhoz nem tér-e vissza késői eredmény? Az `AppSettingsLoader` ettől külön az indulási szabályküszöböket olvassa. |

A konkrét tárolóosztályok, fájlhelyek és további töréspontok a [tárolási/export fejezetben](tarolas-es-export.md), az ablakok eseménykezelői a [Desktop fejezetben](desktop-folyamatok.md) szerepelnek. Ezeknél általában a szolgáltatás visszatérése és a felületi állapot beállítása közötti sor a leghasznosabb megállási pont.

## 12. Tudástár és gyakorlótér

Tudástárnál indíts keresést, majd nyiss meg egy SQL-megállapításból hivatkozott cikket. Figyeld a `SqlKnowledgeCatalog.Search`, `ForRule`, valamint a `SqlKnowledgeViewModel.OpenRule`/`OpenArticle` metódusokat. A keresésnek és a szabályazonosító szerinti navigációnak ugyanarra a cikkre kell mutatnia.

Gyakorlásnál a `PracticeCatalog.Load` után a `PracticeViewModel.ChooseNode`, `Submit`, majd `PracticeSession.Submit` és `Explanation` a fontos pontok. Nézd meg a kiválasztott csomópont útvonalát és a feladat megoldókulcsát. Egy rossz válasz után javítsd a választ: az első és a legutóbbi próbálkozás külön érték maradjon. Tudáspróbában a helyesség csak `Finish` után jelenhet meg. Ezek helyi mintatervek; nem kell hozzájuk adatbázis.

## 13. Kivétel és napló: hol keresd az okot?

A technikai napló alaphelye Windows alatt:

```text
%LOCALAPPDATA%\SqlPlanVisualizer\Diagnostics\diagnostic-yyyy-MM-dd.jsonl
```

Egy sor egy JSON-bejegyzés. A dátum és idő UTC. A `DiagnosticLog.Write` a műveletet, a kivételtípusokat, SQLSTATE-et és hívási kereteket tárolja. Mérési hiba esetén a `Context` tartalmazhat műveletazonosítót, fázist, eltelt időt, időkeretet és kört. SQL, jelszó, tesztparaméter és nyers kivételüzenet nincs a naplóban.

Ha például `NpgsqlException` alatt `TimeoutException` szerepel, a konkrét `DiagnosticPhase` alapján keresd, hogy kapcsolódás, eredményellenőrzés, bemelegítés vagy mért kör akadt el. Töréspontnak jó a `DatabaseServiceBoundary.CreateError`, a `RunMeasuredAsync` catch ága és a `DiagnosticLog.Write`.

Szükség esetén az **Exception Settings** ablakban állíts be megállást az érintett kivételtípus dobásakor. Az általános „minden kivételnél állj meg” sok szándékosan kezelt elágazást is megállít. Egy `OperationCanceledException` a felhasználói megszakítás normális része lehet; nézd meg, melyik token jelezte a leállást.

## 14. Miből látod, hogy végigértél?

Egy funkciót akkor követtél végig, ha meg tudod mutatni mind az öt pontot:

1. Melyik felületi esemény/parancs indította, és mi volt a bemenet?
2. Melyik szolgáltatás és szabály hozta a döntést, milyen feltétel alapján?
3. Mi lett a kimeneti modell, és hibánál mi maradt meg belőle?
4. Milyen feltétel engedte az eredményt az aktuális munkamenetbe?
5. Melyik nézetmodell-tulajdonságot olvasta ki a XAML, vagy melyik fájl/adatbázis-objektum változott meg?

A működési és debuggerútmutató egymást egészíti ki: az előbbi megmagyarázza a szerkezetet, ez pedig konkrét megállási pontokat ad hozzá. Egy hibánál először a réteghatárokat ellenőrizd, és csak a hibás szakasz belsejében lépkedj sorról sorra.
