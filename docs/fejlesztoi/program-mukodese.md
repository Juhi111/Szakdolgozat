# A SqlPlanVisualizer működése a belépéstől az eredményig

Ez az útmutató a jelenlegi kód hívásláncait követi. A célja, hogy egy új olvasó ne csak azt lássa, melyik fájl hol található, hanem azt is, milyen adat kerül bele, milyen döntés születik benne, és ki használja az eredményt. A kódbeli kommentek helyi magyarázatot adnak; a teljes folyamat itt követhető.

## Olvasási sorrend

1. Ez a fejezet: a program gerince, az adatmodellek és a fő folyamatok.
2. [Desktop: felület, parancsok és állapotok](desktop-folyamatok.md): kattintástól a WPF-bindingig, navigációval és megszakítással.
3. [SQL-felismerés és átírási szabályok](sql-szabalyok.md): collectorok, szabálymotor, konkrét átírások és kihagyási feltételek.
4. [Adatbázis, mérés és rutinok](adatbazis-es-rutinok.md): parser, SQL-végrehajtás, paraméterjavaslat és rutinmentés.
5. [Tárolás, előzmények, export és napló](tarolas-es-export.md).
6. [Hibakeresési útmutató](debug-utmutato.md): reprodukálható példák és töréspontok.

A fájlhivatkozások a repóban lévő forrásokra mutatnak. A töréspontokat metódusnévvel azonosítjuk, mert a sorszámok a kód módosításával eltolódnak.

## 1. A projektek felelőssége

| Projekt | Mit végez? | Mit ad tovább? |
| --- | --- | --- |
| `SqlPlanVisualizer.Desktop` | WPF-ablakok, parancsok, kijelölés, navigáció, folyamatjelzés | Felhasználói szándékot és bemeneti pillanatképet a szolgáltatásoknak; megjeleníthető állapotot a XAML-nek |
| `SqlPlanVisualizer.Core` | Saját adatmodellek, megfigyelési szabályok, átírások összeállítása, mérések értelmezése, tudástár és gyakorlás | Találatokat, javaslatokat, jelentéseket és tervmegjelenítési adatokat |
| `SqlPlanVisualizer.Infrastructure` | PostgreSQL-parser, konkrét AST-átírások, Npgsql, fájlrendszer, PDF és diagnosztikai napló | Feldolgozott SQL-t, terveket, katalógusadatokat, mérési és mentési eredményt |
| `SqlPlanVisualizer.Tests` | Core- és Infrastructure-tesztek; külön PostgreSQL-integrációs esetek | A szabályok, összehasonlítás, rutinok és tárolás regresszióinak jelzése |
| `SqlPlanVisualizer.Desktop.Tests` | Windows/WPF-nézetmodellek, állapotváltások és vezérlők tesztjei | A felületi bekötések és későn visszaérkező műveletek ellenőrzése |

A Core interfészei a rétegek szerződései. Például az `IRewriteExecutionService` azt mondja meg, milyen bemenetből milyen mérési jelentés kell; a tényleges PostgreSQL-végrehajtást a `PostgreSqlRewriteExecutionService` valósítja meg. Tesztben ugyanennek a szerződésnek kontrollálható helyettesítője használható.

A [projektfájlokban](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/SqlPlanVisualizer.Infrastructure.csproj) a `pgsqlparser` biztosítja a PostgreSQL nyelvi feldolgozás alapját, az `Npgsql` az adatbázis-elérést, a `QuestPDF` a PDF előállítását. A [Desktop](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/SqlPlanVisualizer.Desktop.csproj) `CommunityToolkit.Mvvm` parancsokat és megfigyelhető állapotot használ. Ezek köré kerülnek a program saját, feladatspecifikus szabályai.

## 2. Hol indul a program?

A kézzel írt forrásban nem kell `Main` metódust keresni: a WPF az alkalmazásdefinícióból generálja a belépést. Az [App.xaml](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/App.xaml) `StartupUri` értéke a `Views/OptimizationPreview/OptimizationPreviewWindow.xaml` fájl. Ez a jelenlegi főablak; a nevében szereplő „Preview” nem egy másik, párhuzamos alkalmazást jelent.

A sorrend:

1. Az [App](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/App.xaml.cs) konstruktora beköti a nem kezelt UI- és folyamathibák naplózását, és beállít egy WPF-szövegkijelölési kapcsolót.
2. Az [OptimizationPreviewWindow](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/OptimizationPreview/OptimizationPreviewWindow.xaml.cs) `InitializeComponent()` hívása felépíti a XAML-ben leírt felületet.
3. `AppSettingsLoader.Load()` beolvassa a konfigurációt. `OptimizationServiceFactory.Create(...)` létrehozza az egy munkamenetben használt szolgáltatásokat.
4. A főablak `DataContext` értéke a létrehozott `QuickOptimizationViewModel`. Ettől kezdve a `{Binding ...}` kifejezések ennek az objektumnak a tulajdonságait és parancsait használják.
5. A főablak beköti az ablakkezelést igénylő eseményeket: fájlválasztás, export, megerősítés, fülváltás, bezárás. Bezáráskor a nézetmodell `CancelAll()` hívása megszakítja a folyamatban lévő munkát.

Az [OptimizationServiceFactory.Create](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Services/OptimizationServiceFactory.cs) a fő összeállítási pont. Az `AnalysisServiceFactory`-ból megkapja az SQL-, terv- és kombinált elemzőket; létrehozza az átíró motort, a mérési szolgáltatást, a metaadat-előkészítőt és a rutinszolgáltatást; ezeket átadja a fő nézetmodellnek. A gyárak kódjából látszik, melyik konkrét megvalósítás van ténylegesen bekötve.

## 3. Milyen adatok haladnak át a programon?

| Adatmodell | Jelentése | Tipikus előállító → fogyasztó |
| --- | --- | --- |
| `SqlParseSummary` / `SqlStatementSummary` | Feldolgozhatóság, utasítástípus, szöveghatárok, felismert SQL-előfordulások | `PostgreSqlQueryService` → `SqlAnalysisService`, átírás-előkészítés |
| `...Occurrence` | Egy konkrét minta, például egy oszlopon végzett számítás adatai | Collector → az adott SQL-elemzési szabály |
| `SqlAnalysisFinding` | A felismert mintáról szóló megállapítás és annak bizonyítéka | Elemzési szabály → részletek, tudástári kapcsolat |
| `SqlRewriteSuggestion` | Eredeti SQL, javasolt SQL, szabály, feltételek, esetleges részlépések | Átíró szabály/motor → javaslatkártya, összehasonlító |
| `ExecutionPlan` / `PlanNode` | Egy EXPLAIN dokumentum terve és csomópontjai | `PostgreSqlPlanService` → tervelemző, tervrajzolás |
| `CombinedAnalysisResult` | Egy kiválasztott SQL–terv pár összekapcsolt megállapításai | `CombinedAnalysisService` → felület, archívum |
| `RewriteExecutionReport` | Sorazonosság, mérési sorozat, mért tervek és időbélyeg | `PostgreSqlRewriteExecutionService` → összehasonlító |
| `SqlRewriteComparison` | Az eredeti és javasolt elemzés közös, megjeleníthető eredménye | `SqlRewriteComparisonService` → eredmények és tervek füle |
| `RoutineOptimizationPlan` | Eredeti teljes rutin, paraméterek, kiemelt SQL-változások, teljes javasolt definíció | `RoutineOptimizationService.PrepareAsync` → tesztelés, előnézet, mentés |
| `RoutineTestReport` | Az adott rutintervhez és tesztesetekhez tartozó ellenőrzések | `RoutineOptimizationService.TestAsync` → menthetőség és `ApplyAsync` |

Az előfordulás, a megállapítás és az átírás három külön dolog. Egy `SELECT *` előfordulásból lehet megfigyelés, de a program nem találhatja ki, hogy a felhasználó mely oszlopokat akarja elhagyni. Ezért nem minden megfigyeléshez tartozik automatikus átírás.

## 4. SQL beírásától a javasolt SQL megjelenéséig

A [QuickOptimizationViewModel](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.cs) `SqlText` tulajdonsága kapja a szerkesztő tartalmát. Szövegváltozáskor a régi mérések és a régi elemzés érvényüket vesztik. A „Csak SQL-javaslatok” művelet az `OptimizeCommand` parancson keresztül az `OptimizeAsync()`, majd SQL-bemenetnél az `AnalyzeSqlCoreAsync(false)` metódusba jut.

1. **Bemenet és munkamenet:** a nézetmodell elmenti az SQL-t, a kapcsolatot és a verziószámokat. Az élő javaslatkészítési felület kapcsolatot kér, mert metaadat-előkészítést is használ. A SELECT-et ez a lépés még nem méri le.
2. **Nyelvi feldolgozás:** `AnalysisWorkflowService.AnalyzeSqlAsync()` háttérfeladatban meghívja a `PostgreSqlQueryService.ParseSummary()` metódust. A `PostgreSqlQueryParser` AST-t, azaz a nyelvi szerkezetet leíró fát készít. A parser nem szöveges kereséssel dönti el, hogy egy `WHERE` melyik SELECT-hez tartozik.
3. **Minták összegyűjtése:** a `PostgreSqlQueryService` a gyökérszintű SELECT teljes fáját bejárja. A `SqlAstCollectorFactory` collectorai a megfelelő csomópontokból előfordulásokat töltenek a `SqlStatementSummary` listáiba. A collector a környezetet is figyeli: például egy szűrés és egy kimeneti kifejezés nem minden szabálynál kezelhető ugyanúgy.
4. **Megfigyelések:** `SqlAnalysisService.Analyze()` az összefoglalóra futtatja a regisztrált `ISqlAnalysisRule` szabályokat. Ezek nem futtatnak SQL-t és nem módosítanak adatot: találatokat adnak vissza.
5. **Átírás előkészítése:** a nézetmodell egyetlen érvényes SELECT-et enged tovább. `MetadataRewritePreparationService.SuggestAsync()` lekéri a szükséges és feloldható tábla-, oszlop- és kulcsadatokat, majd ezekkel állítja össze az átírási lehetőségeket.
6. **Átírás:** `SqlRewriteService.SuggestCombinedStatement()` az adott utasítás szövegén dolgozik. Az automatikus lánc mindig az aktuális SQL első alkalmazható módosítását választja, majd az új SQL-en újrakezdi a szabályvizsgálatot. Az alternatívák külön javaslatok maradnak. A ciklusfigyelés és a lépéshatár megakadályozza, hogy egymást visszafordító szabályok végtelenül fussanak.
7. **Közzététel:** visszatéréskor a nézetmodell ellenőrzi, hogy még ugyanaz-e az SQL, a kapcsolat és a munkamenet. `PublishRewriteSuggestions()` kártyanézetmodelleket készít, `ShowSqlAnalysis()` átadja a megállapításokat a részleteknek. A `PropertyChanged` értesítések miatt a XAML újraolvassa az érintett tulajdonságokat.

Például az `id IN (1)` mintát a `PredicateSimplificationCollector` ismerheti fel. A `SingletonInRule` ebből megfigyelést készít; a külön `SingletonInRewriteRule` pedig az átíró motorban az `id = 1` javaslatot állítja elő. A felület nem a figyelmeztetés szövegéből gyárt SQL-t.

Az átírók családjait, regisztrációját és minden szabály alkalmazási feltételeit az [SQL-szabályok fejezet](sql-szabalyok.md) részletezi.

## 5. Tervlekérés, eredményellenőrzés és mérés

Három eltérő felhasználói művelet van:

| Művelet | Mi fut le? | Mi jelenik meg? |
| --- | --- | --- |
| Csak SQL-javaslatok | Parser, szabályok, szükség szerint katalóguslekérdezések | Javasolt SQL és megfigyelések; nincs igazolt eredményegyezés vagy gyorsulás |
| Terv lekérése | Az eredeti SELECT `EXPLAIN ANALYZE` futtatása | Mért eredeti terv és megállapítások |
| Optimalizálás és összehasonlítás / kártya mérése | Előfeltétel-ellenőrzés, két eredmény összehasonlítása, bemelegítés és ismételt EXPLAIN ANALYZE | Sorazonosság, futásidők, eredeti és javasolt terv |

A közös [OptimizeAndMeasureAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.Workspace.cs) először elkészíti a javaslatokat, majd sorban meghívja rájuk a `MeasureCoreAsync()` metódust. Ha nincs javaslat, az eredeti SELECT mért tervét kéri le. Egy meglévő kártya mérőgombja közvetlenül a `MeasureCoreAsync()` ágat használja.

A mérés híváslánca:

1. `QuickOptimizationViewModel.MeasureCoreAsync()` létrehozza a megszakítási tokent és a folyamatjelzést, kiüríti a kártya korábbi mérését.
2. `QuickOptimizationMeasurementService.MeasureAsync()` ellenőrzi az eredeti SELECT-et, becsült tervet kér hozzá, és létrehozza az eredeti SQL–terv párt.
3. `SqlRewriteComparisonService.CompareAsync()` ellenőrzi a forrásazonosságot és az átírás adatbázisfüggő feltételeit. A régebben elkészült javaslat önmagában nem elegendő engedély a futtatásra.
4. `PostgreSqlRewriteExecutionService.RunMeasuredAsync()` végzi a tényleges sorazonosság-ellenőrzést és mérést. A két SELECT azonos `RepeatableRead` tranzakcióban, olvasási környezetben fut.
5. `CheckResultsAsync()` előbb összeveti a kimeneti oszlopok szerkezetét, majd materializált eredményekből mindkét irányú `EXCEPT ALL` különbséget és a két eredmény darabszámát kéri. Az `ALL` miatt a duplikált sorok darabszáma is számít. Az összehasonlítás nem sorrendellenőrzés. Az összehasonlító SQL ebben a C# metódusban áll össze, nem külön `.sql` fájlban.
6. Rutinmérésnél az eltérés vagy nem eldönthető egyezés megállítja a folyamatot a bemelegítés előtt. Sima SQL-mérésnél az idők ettől még elkészülhetnek, de az egyezés hiánya megmarad a jelentésben. A folytatás mindkét változat bemelegítése, majd a mérési párok futtatása. A jelentés a már elkészült eredményellenőrzést későbbi mérési hiba esetén is megőrizheti.
7. A `QueryBenchmark` a futásidők mediánjából, a szóródó tartományok átfedéséből és a különbség nagyságából készít értékelést. Az 1 ms alatti vagy bizonytalan különbséget nem állítja be biztos gyorsulásnak; üres eredményből sem értékel gyorsulást.
8. A nézetmodell `ViewComparison()` hívása átadja az eredményt az `AnalysisWorkspace`, `QueryPlansViewModel` és `DiagnosticsViewModel` objektumoknak. A kártya `Comparison` tulajdonsága frissíti az eredmény- és mérési táblázatot is.

Az adatbázis időkorlátai, a mért tervek kiválasztása, a tranzakció lezárása és a hibakategóriák az [adatbázisos fejezetben](adatbazis-es-rutinok.md) szerepelnek. A mérés az adott adatokra és környezetre vonatkozó ellenőrzés, nem minden lehetséges bemenetre szóló ekvivalenciabizonyítás.

## 6. Hogyan lesz a JSON-ból olvasható terv?

A `PostgreSqlPlanService.ParsePlans()` a JSON-ból `ExecutionPlan` és `PlanNode` modelleket készít. A közös mezők külön tulajdonságot kapnak; a további EXPLAIN-mezők az `AdditionalProperties` gyűjteményben maradnak. Ezért a rajzoló és a részletező ugyanabból a tervből dolgozhat akkor is, ha egy mezőhöz nincs külön C#-tulajdonság.

A `PlanAnalysisService.AnalyzePlans()` bejárja a csomópontokat, és mindegyiken meghívja az `IPlanAnalysisRule` szabályokat. A kontextusban a szülő és a stabil útvonal is elérhető. A `1.2.1` például a gyökér második gyermekének első gyermekét azonosítja; nem adatbázisbeli objektumazonosító.

A `CombinedAnalysisService.Analyze()` csak a kiválasztott SQL- és tervpárhoz tartozó találatokat kapcsolja össze. A kapcsolt szabályok figyelik a tábla/alias azonosságát és a támogatott feltétel AST-aláírását. Nem elég, hogy valahol szerepel egy hasonló nevű oszlop, és a tervben valahol sok a kiszűrt sor.

A felületi út: `QueryPlansViewModel.ShowAnalysis()` vagy `ShowComparison()` → a tervhez kötött WPF-vezérlő → `PlanGraph.Build()` által számolt csomópontpozíciók → `PlanGraphView`. Kattintáskor a kijelölt `PlanNode` alapján rövid műveletmagyarázat és az adott csomópont adatai jelennek meg. Az EXPLAIN költség nem ezredmásodperc; a sor- és időadatoknál a ciklusszám is számít. A szülő ideje tartalmazhatja a gyermek munkáját, ezért a program nem adja egyszerűen össze a fa összes idejét.

## 7. A rutinoptimalizálás három lépése

A rutinok folyamata ugyanazt az SQL-átíró és mérő motort használja, de külön kezeli a teljes definíciót és az abból kiemelt SELECT-eket.

### 7.1. Keresés és előkészítés

`RoutineBatchViewModel.ScanAsync()` → `IRoutineCatalogService.SearchAsync()`: a keresés katalógusadatokat olvas, és kijelölhető jelölteket készít. Ekkor még nem elemez minden teljes definíciót.

`PrepareSelectedAsync()` → `GetDefinitionAsync()` → `RoutineOptimizationService.PrepareAsync()`: csak a kijelölt rutinok definíciója kerül a nyelvi feldolgozóhoz. A szolgáltatás megkeresi a statikus SELECT-eket, a paramétereket és a futtatási környezet függőségeit. A helyi állapottól vagy korábbi írástól függő SELECT-et nem kezeli automatikusan önállóan futtathatónak.

Az átírt SELECT-ek eredeti helyükre kerülnek vissza. A `RoutineOptimizationPlan` egyszerre tárolja az SQL-szintű változásokat és a teljes `ReplacementDefinition` szöveget. A környező `IF`, `RAISE`, `RETURN QUERY` és más rutinlogika megtartása a forráshatárok helyes kezelésétől függ. A részletes parser- és visszaillesztési láncot az [adatbázis és rutinok fejezet](adatbazis-es-rutinok.md) mutatja.

### 7.2. Tesztértékek, ellenőrzés és mérés

`ReviewAsync()` → `TestItemsAsync()` → `TestOneAsync()`: a nézetmodell sorban dolgozza fel a rutinokat. A hiányzó tesztértékekhez `SuggestTestCasesAsync()` hívással mintát kérhet. A paraméter–oszlop kapcsolatból készülő kis mintalekérdezés még nem a teljes eredeti SELECT futtatása.

`RoutineOptimizationService.TestAsync()` a paraméterekkel kitöltött eredeti és javasolt SELECT-eket a közös mérőnek adja. A teljes függvényt/eljárást nem hívja meg. Több SELECT és több teszteset esetén a jelentés megőrzi, melyik teszt melyik SQL-hez tartozott.

A `RoutineTestReport.Outcome` összesít: eltérés vagy hibás ellenőrzés; hiányos mérés; csak üres találatok; igazolt eredmény. Menthetőséghez minden érintett SELECT-hez kell teljes ellenőrzés és legalább egy nem üres, egyező teszteset. A nézetmodell a tesztérték módosításakor érvényteleníti a régi jelentést.

### 7.3. Előnézet és mentés

A teljes definíció előnézete külön `RoutineDefinitionPreviewWindow` ablakban jelenik meg; a `RoutineDefinitionView` a teljes módosított SELECT-et emeli ki. Ez megjelenítés, nem adatbázismódosítás.

`SaveSelectedAsync()` → `SaveOneAsync()` → `RoutineOptimizationService.ApplyAsync()` → `PostgreSqlRoutineUpdateService.ApplyAsync()`: a mentés külön indítható művelet. A szolgáltatás ellenőrzi, hogy a mérési jelentés valóban ehhez az aktuális tervhez és adatbázishoz tartozik-e. Az adatbázisos mentő újraolvassa a rutin azonosságát és definícióját, és tranzakcióban végzi a módosítást.

Minden rutin külön tranzakció. A második rutin hibája nem vonja vissza az első már visszaigazolt mentését. Megszakításkor a következő rutin már nem indul el. Bizonytalan véglegesítésnél a program nem állíthatja biztosan sem a sikert, sem a visszavonást: az érintett rutint újra kell tölteni.

## 8. Offline elemzés, előzmények és export

Az `OfflineAnalysisViewModel` fájlból olvas tervet, opcionálisan SQL-t. Csak JSON esetén önálló tervelemzés készül. SQL esetén a felhasználó kiválasztja és megerősíti a megfelelő SQL–terv párt; ezután a helyi átíró motor is készíthet javaslatokat. Az offline eredmény nem kap élő adatbázisból igazolt előfeltételeket vagy futási összehasonlítást.

A `QuickHistoryViewModel` az aktuális állapot pillanatképét menti vagy egy korábbit tölt vissza. Az `AnalysisHistoryMapper` alakítja az élő objektumokat tárolható adatokra: például a `PlanNode` objektumhivatkozás helyett stabil csomópontútvonalat használ. A forrás-SQL és JSON mentése külön beállítás. A visszatöltés nem kér le automatikusan új EXPLAIN-t.

A `.sql` export a kiválasztott javaslat szövegét, a JSON-export a meglévő tervet, a PDF az elemzési adatokat használja. Az export nem indít új mérést. A pontos fájlhelyek, formátumok és exporthívások a [tárolási fejezetben](tarolas-es-export.md) találhatók.

## 9. Tudástár és gyakorlótér

A Core `KnowledgeCatalog` a beágyazott részletes cikkeket, a `SqlKnowledgeCatalog` az alapfogalmakat, átírásokat, műveletleírásokat és megfigyeléseket rendezi közös kereshető tartalommá. A szabályazonosító köti össze a megállapítást a magyarázattal. A keresés ékezet- és kisbetűfüggetlen, és minden beírt keresőszót megkövetel.

A `PracticeCatalog.Load()` minden munkamenethez új feladatmodelleket tölt be, és ellenőrzi a feladatok/megoldások/cikkhivatkozások következetességét. A `PracticeSession` tárolja a válaszokat, a segítségkérést és a lezárást. A `PracticeViewModel` alakítja ezt felületi állapottá. A mintatervek helyi adatok, a gyakorlás nem futtatja a példák SQL-jét az adatbázisban.

Segített módban a válasz után látható a visszajelzés. Tudáspróbában a helyesség csak lezárás után jelenik meg. Az első és a legutóbbi válasz külön tárolása miatt az újrapróbálás nem írja felül az első próbálkozás értékelését.

## 10. Miért vannak verziók, megszakítások és újraellenőrzések?

Az `await` alatt a felhasználó másik SQL-t adhat meg, kapcsolatot válthat vagy másik eredményt nyithat meg. A `CancellationToken` kéri a munka leállítását, de egy már visszaérkezett válasz ettől még létezhet. Ezért a nézetmodellek a közzététel előtt a bemenet/kapcsolat/munkamenet verzióját is ellenőrzik. Ez akadályozza meg, hogy egy régi válasz felülírja az új felületet.

A navigáció verziója külön kérdés: egy elkészült eredmény megtartható úgy is, hogy a program nem rántja vissza a felhasználót arra a fülre, ahonnan közben elnavigált. A `Can...` tulajdonságok a gombok engedélyezését adják; a szolgáltatási ellenőrzések a művelet tényleges feltételeit védik. Az utóbbiakra közvetlen hívásnál és tesztben is szükség van.

A forráspozícióknál két koordinátarendszerre kell figyelni: a PostgreSQL parser helyei általában UTF-8 bájtpozíciók; a .NET szövegkivágás karakterindexeket használ. A `PostgreSqlQueryService` a teljes utasítás `TextStart`/`TextLength` adatait konvertálja, míg a collectorok `SourceOffset` értékei parsereredetűek lehetnek. Ezeket nem szabad átváltás nélkül `Substring` indexnek tekinteni. A konkrét adapter és felhasználási hely dönti el, melyik érték milyen egységben van.

## 11. Honnan indulj egy új módosításnál?

| Feladat | Első olvasandó hely |
| --- | --- |
| Egy gomb működésének módosítása | Az adott XAML `Command`/`Click` kötése, majd a nézetmodell metódusa |
| Egy SQL-minta felismerése | `SqlAstCollectorFactory`, az adott collector és `SqlStatementSummary` |
| Egy figyelmeztetés tartalma | Az adott elemzési szabály és a Core szöveg-/tudástárkatalógus |
| Egy automatikus átírás | `SqlRewriteRuleFactory`, a szabály családjának közös végrehajtója és a konkrét szabály |
| Hibás eredményegyezés vagy mérés | `SqlRewriteComparisonService`, `PostgreSqlRewriteExecutionService`, `QueryBenchmark` |
| Rutinból rossz SELECT vagy rossz visszaillesztés | `RoutineOptimizationService` és a parser/forrásszakasz-feldolgozás |
| Jó belső eredmény, rossz megjelenítés | `ViewComparison`/`Publish...`, a cél nézetmodell, `PropertyChanged`, a XAML `DataContext` |
| Hibás archívum vagy PDF | `AnalysisHistoryMapper`, a tárolási és export szolgáltatások |

Először a [hibakeresési útmutató](debug-utmutato.md) egy megfelelő forgatókönyvét érdemes végigjárni. Így a módosítás előtt látható, melyik rétegben tér el az adat a várttól.
