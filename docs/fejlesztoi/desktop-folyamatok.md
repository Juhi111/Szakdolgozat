# A Desktop réteg működése és hibakeresése

Ez az útmutató a Windowsos WPF-alkalmazás belépési pontjait, állapotkezelését és felületi folyamatait követi. A `Desktop` réteg gyűjti a bemenetet, elindítja a szolgáltatást, majd a visszaadott modelleket WPF-kötésekkel megjeleníti. Az SQL feldolgozása, az átírási szabályok és az adatbázis-végrehajtás nem a gombok eseménykezelőiben található.

A fájlhivatkozások a repón belül relatívak. A töréspontokat metódusnév szerint érdemes felvenni; a sorszámok a kommentek és a későbbi módosítások miatt változhatnak.

## 1. Indulás és a függőségek összekötése

1. Az [App.xaml](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/App.xaml) `StartupUri` értéke az `OptimizationPreviewWindow.xaml` főablakra mutat. A WPF generálja a tényleges `Main` belépési pontot; nem kell saját `Program.cs`-t keresni.
2. Az [App konstruktora](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/App.xaml.cs) beköti a nem kezelt UI- és folyamathibák naplózását a `DiagnosticLog.Default.Write` hívásra. A naplózás önmagában nem nyeli el a hibát. Ugyanitt szerepel a WPF szövegkijelölési kompatibilitási kapcsolója.
3. Az [OptimizationPreviewWindow konstruktora](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/OptimizationPreview/OptimizationPreviewWindow.xaml.cs) meghívja az `InitializeComponent()` metódust. Ez hozza létre a XAML vezérlőit és kötéseit.
4. Az [AppSettingsLoader.Load](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Configuration/AppSettingsLoader.cs) az alkalmazás futtatási könyvtárából olvassa az `appsettings.json`-t. Ellenőrzi a szabályok küszöbeit. Hiányos vagy hibás konfiguráció esetén a főablak hibaüzenetet ad és leállítja az alkalmazást.
5. Az [OptimizationServiceFactory.Create](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Services/OptimizationServiceFactory.cs) felépíti a szolgáltatásokat és a `QuickOptimizationViewModel` példányt. A főablak ezt rendeli a `DataContext` tulajdonsághoz.
6. A főablak az előzménykezelőnek átadja a PDF-mentési és törlésmegerősítési visszahívásokat. Bezáráskor a folyamatban lévő gyakorlást ellenőrzi, majd `CancelAll()` hívással megszakítást jelez az aktív műveleteknek.

A szolgáltatásgyárak szerepe:

| Hely | Mit hoz létre / köt össze? | Mi használja? |
| --- | --- | --- |
| [AnalysisServiceFactory.Create](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Services/AnalysisServiceFactory.cs) | SQL-, terv- és kombinált elemzők, konfigurált szabályok, `AnalysisWorkflowService` | Élő elemzés és offline elemzés |
| `OptimizationServiceFactory.Create` | Alapértelmezett `SqlRewriteService`, `PostgreSqlExplainService`, metaadat-szolgáltatások, `SqlRewriteComparisonService` és `QuickOptimizationMeasurementService` | SQL-javaslatok és összehasonlító mérés |
| Ugyanitt | `MetadataRewritePreparationService` | Metaadatot is használó SQL- és rutinelőkészítés |
| Ugyanitt | `RoutineOptimizationService` | Rutinok előkészítése, tesztelése, mentése |
| [QuickOptimizationViewModel konstruktora](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.cs) | Rutinböngésző, rutinos munkamenet, tervnézet, megállapítások, offline bemenet és előzmények; parancsok és visszahívások | A főablak résznézetei |

A konstruktorok a kapcsolatokat készítik elő. Az adatbázison való munka a megfelelő felhasználói parancs végrehajtásakor indul.

## 2. Hogyan jut az eredmény a felületre?

A főablak [XAML-fájlja](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/OptimizationPreview/OptimizationPreviewWindow.xaml) `Command` kötésekkel indítja a nézetmodell műveleteit. Az `AsyncRelayCommand` aszinkron metódust hív; a `RelayCommand` rövid szinkron műveletet. A nézetmodellek `ObservableObject` alapúak: a `SetProperty`, `OnPropertyChanged` vagy a CommunityToolkit által generált tulajdonság értesíti a WPF-et.

| Látható terület | Állapot tulajdonosa | A megjelenítéshez átadott adat |
| --- | --- | --- |
| SQL-szerkesztő, fő státusz, munkafolyamatgombok | `QuickOptimizationViewModel` | `SqlText`, `StatusMessage`, foglaltsági és engedélyezési tulajdonságok |
| Javasolt SQL és mérési kártyák | `QuickOptimizationSuggestionViewModel` | `Suggestion`, `Comparison`, `MeasurementSamples`, mérési feliratok |
| Tervek | `QueryPlansViewModel` | `Original`, `Suggested`, `Comparison`, kiválasztott csomópont |
| Részletek | `DiagnosticsViewModel` | SQL-, terv- és kombinált megállapítások közös kártyalistája |
| Rutinok | `RoutineBatchViewModel` és `RoutineOptimizationItemViewModel` | Katalógusjelöltek, előkészített rutinok, tesztesetek, riportok, menthetőség |
| Offline elemzés | `OfflineAnalysisViewModel` | JSON-tervek, SQL-utasítások, kiválasztott pár, megerősítés |
| Tudástár | `SqlKnowledgeViewModel`, külön ablakban `KnowledgeViewModel` | Szűrt cikkek, kijelölt cikk és példa |
| Gyakorlótér | `PracticeViewModel` / `PracticeSession` | Mintaterv, válaszpiszkozat, rögzített válasz, értékelés |
| Előzmények | `QuickHistoryViewModel` | Mentett bejegyzések és a kiválasztott elem |

Az [AnalysisWorkspace](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/AnalysisWorkspace.cs) együtt tartja az összetartozó elemzést, SQL-forrást és összehasonlítást. `Publish()` cseréli az aktuális tartalmat, `Clear()` ürít, `Capture()` menthető pillanatképet ad. A `ViewComparison()` publikálja a tervpárt a munkaterületnek, a `Plans` nézetmodellnek és a `Diagnostics` nézetmodellnek. Emiatt ugyanazt a mérési eredményt mutatja a kártya, a tervfül és a részletek.

Az eredmény „kiírása” tehát többnyire nem külön rajzolóhívás: tulajdonságérték változik, értesítés indul, a kötés újraolvassa az értéket. Kivétel például a `PlanGraphView`, amely a tervből WPF-alakzatokat hoz létre.

## 3. Élő SQL: beolvasástól az átírásig és mérésig

### Bemenet és érvénytelenítés

A beillesztés a `SqlText` setterét éri el. A fájlbemenet útja: `OpenSqlCommand` → `OpenSqlAsync()` → `FileDialogService.SelectSqlFile()` → `LoadSqlAsync()` → `ITextFileReader.ReadAsync()`. A fájl tartalma csak akkor kerül a szerkesztőbe, ha közben nem indult újabb betöltés és a felhasználó nem módosította az SQL-t.

A [ResetForNewSql](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.Workspace.cs) megszakítja az előző munkát, növeli az SQL-verziót, és eltávolítja az érvénytelen javaslatokat, terveket és megállapításokat. Ezért az előző SQL mérésének késői befejezése nem írhatja felül az új szerkesztést.

### Csak elemzés és javaslatkészítés

1. `OptimizeCommand` → `OptimizeAsync()`: a választott bemeneti mód alapján SQL- vagy rutinfolyamatra lép.
2. SQL-nél az [AnalyzeSqlCoreAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.cs) rögzíti az SQL-t, a kapcsolatot és a verziókat, majd `_workflow.AnalyzeSqlAsync()` hívással feldolgozza a szöveget.
3. Az automatikus SQL-átíráshoz sikeres feldolgozás és egyetlen `SELECT` szükséges. A többutasításos vagy más típusú bemenet státuszüzenetet kap.
4. A gyár által bekötött `_sqlPreparation.SuggestAsync()` metaadat-előkészítéssel készíti a javaslatokat. A nézetmodell szolgáltatás nélküli útja a `_rewriteService.SuggestCombinedStatement()` hívást használja.
5. A kérés aktuális voltának ellenőrzése után `PublishRewriteSuggestions()` kártyákat készít. A `ShowSqlAnalysis()` a terv nélküli elemzést teszi közzé. Az itt használt helykitöltő terv nem tényleges EXPLAIN-eredmény.
6. `RefreshExperimental()` felépíti a kézzel választható további átírások paneljét. A `RecordCurrentAsync()` a beállítások szerint menthet előzményt. A felület csak akkor vált automatikusan fülre, ha közben a felhasználó nem navigált máshová.

A [ExperimentalRewriteViewModel.Create](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/ExperimentalRewriteViewModel.cs) a kijelölt opcionális módosításokból új javaslatot készít. A [fő nézetmodell visszahívása](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.Experimental.cs) ellenőrzi az SQL-, kapcsolat- és panelazonosságot, majd az új kártyát hozzáadja a listához. Ez nem hajtja végre az SQL-t, és nem törli a többi kártya meglévő mérését.

### Eredmény-ellenőrzés és futásidőmérés

Az egyedi kártya `MeasureCommand` parancsa a `MeasureCoreAsync(card, false)` hívást indítja. Az összetett „optimalizálás és összehasonlítás” művelet [OptimizeAndMeasureAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.Workspace.cs) metódusa először elemzi az SQL-t, majd sorban megméri az automatikus javaslatokat. Ha nincs automatikus javaslat, az eredeti SQL tervét kéri le.

A mérési lánc: `MeasureCoreAsync()` → [QuickOptimizationMeasurementService.MeasureAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/QuickOptimizationMeasurementService.cs) → [SqlRewriteComparisonService](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/SqlRewriteComparisonService.cs) → [PostgreSqlRewriteExecutionService](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PostgreSqlRewriteExecutionService.cs). Az adatbázis-szintű eredményegyezés és ismételt mérés ezen infrastruktúra-szolgáltatások feladata.

A Desktop alapértelmezésben öt mérési párt kér. A folyamatjelzést `OperationProgress<T>` viszi a kártya státuszába. A visszatérés után az aktuális kártyához rendeli a `SqlRewriteComparison` eredményt, megnyitja a tervpárt és a beállítás szerint archivál.

A [QuickOptimizationSuggestionViewModel](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationSuggestionViewModel.cs) a riportból adja a sorazonosság feliratát, a medián futásidőket és a körönkénti táblázatot. A kör zöld jelölése csak igazoltan egyező, nem üres eredmény mellett, abban a körben rövidebb javasolt futásidőre jár. Az üres eredményeket külön kezeli; a puszta kisebb szám nem igazol hasznos gyorsulást.

### Az eredeti terv önálló lekérése

`FetchPlanCommand` → [FetchPlanCoreAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.Analysis.cs) → [ExecutionPlanAnalysisService.FetchActualAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/ExecutionPlanAnalysisService.cs). Ez az út az eredeti SELECT tervét kéri és elemzi, majd `Plans.ShowAnalysis()` és `Diagnostics.Show()` útján jeleníti meg. Az EXPLAIN ANALYZE tényleges adatbázis-végrehajtást jelent; az offline tervmegjelenítéssel nem azonos folyamat.

## 4. Rutinok: egyedi kiválasztás és háromlépéses munkamenet

### Egy rutin kiválasztása

Az [RoutineBrowserViewModel.SearchAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/RoutineBrowserViewModel.cs) név/séma alapján katalógustalálatokat kér. Az eredménylimit 200; ezen a ponton nincs minden rutinra definícióbetöltés vagy mérés. A `SelectedRoutine` megváltozásakor a korábbi betöltés megszakad, majd a `LoadDefinitionAsync()` lekéri a kijelölt definíciót és `_optimization.PrepareAsync()` hívással előkészíti.

A `CanPrepareAnalysis` a feldolgozott rutin alkalmasságát jelzi. Az egyedi kiválasztás `OptimizeSelectedRoutineAsync()` → `RoutineBatch.LoadSelectedAsync()` útján ugyanabba a munkamenetbe kerül, mint a tömeges kiválasztás.

### 1. Szűrés és kijelölés

A [RoutineBatchViewModel](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/RoutineBatchViewModel.cs) `Stage` értéke 0, 1 vagy 2, amely a [RoutineBatchView](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/RoutineBatchView.xaml) három fülét választja.

- `ScanAsync()` csak a katalógust kéri le, majd `RoutineSelectionViewModel` elemekkel feltölti a `Candidates` listát.
- A felhasználó kijelöli a vizsgálandó rutinokat. A kijelölés változása érvényteleníti az előző kijelöléshez tartozó előkészítést.
- `PrepareSelectedAsync()` rögzíti a kijelölteket, sorban betölti a definíciójukat, és `_service.PrepareAsync()` hívással elemzi őket.
- A változtatást tartalmazó, tesztelhető rutin az `Items` listába kerül; a többinél a `Skipped` listába kerül az indok. A katalóguskeresés és a tényleges SQL-mérés így külön lépés.

### 2. Kijelöltek vizsgálata

A `ReviewAsync()` a `TestItemsAsync()` közös útját indítja. Ugyanez a folyamat egyedi rutinra is meghívható a `TestItemAsync()` metódussal.

1. A munkamenet sorban dolgozza fel a még nem lezárt rutinokat. Hiányos tesztesetnél `SuggestItemAsync()` kér mintát a `_service.SuggestTestCasesAsync()` hívással.
2. Az `ApplySuggestions()` a hiányokat pótolja vagy új esetet vesz fel. A [RoutineOptimizationItemViewModel.TryFillMissingValues](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/RoutineOptimizationItemViewModel.cs) nem enged olyan javaslatot elfogadni, amely felülírná a meglévő kézi argumentumokat. A mintajavaslat még nem tesztbizonyíték.
3. Ha a szükséges értékek továbbra is hiányoznak, a rutin kimarad a mérésből, látható indokkal.
4. `TestOneAsync()` pillanatképet készít az esetekről, törli a korábbi riportot, majd `_service.TestAsync()` hívással megméri a kiemelt SELECT-eket.
5. Visszatéréskor ellenőrzi a munkamenet és az adott elem `Revision` értékét, valamint a kérés `Fingerprint` azonosságát. Csak az aktuális bemenethez tartozó riport kerül az elemre.
6. A `Report` setter feltölti a `TestResults` listát és újraszámolja a menthetőséget. A teljes rutin működését nem futtatja végig ez a teszt; a riport a kiemelt lekérdezések vizsgálata.

A `RoutineTestCaseViewModel` paraméterenként `RoutineParameterViewModel` szerkesztőt tartalmaz. Kézi paraméter- vagy esetnévváltozás → `InputsChanged()` → `InvalidateInputs()` → `Revision` nő, a korábbi riport érvényét veszti. Egy sikeres mérés ezért nem használható fel egy később átírt teszteset mentési engedélyeként.

### Előnézet és a mért tervek megnyitása

A [RoutineBatchView.Preview_Click](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/RoutineBatchView.xaml.cs) `PrepareDefinitionDisplayAsync()` hívással elkészíti a megjelenítési modellt, majd külön `RoutineDefinitionPreviewWindow` ablakot nyit vagy aktivál. A [RoutineDefinitionHighlight](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/RoutineDefinitionHighlight.cs) által jelölt szakaszokat a [RoutineDefinitionView.Refresh](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Controls/RoutineDefinitionView.cs) zöld hátterű `Run` elemekké alakítja. Az egész módosított SELECT kiemelést kap; a nézet másolható és csak olvasható.

A „Mért tervek megnyitása” útja: `RoutineCaseResultViewModel.OpenPlansCommand` → `RoutineBatch.OpenPlansAsync()` → [QuickOptimizationViewModel.OpenRoutinePlansAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.RoutinePlans.cs) → `ExecutionPlanAnalysisService.ReadComparisonAsync()`. A már meglévő mérési SQL/JSON adatokból épül a tervpár; ez a gomb nem futtatja újra az adatbázis-lekérdezést.

### 3. Ellenőrzött módosítások mentése

`SaveSelectedAsync()` csak a kijelölt és `CanSaveVerified` állapotú rutinokat rögzíti a mentési listába. A lista a riportpéldányt és az elem revízióját is megőrzi. Az egyes rutinokat a `SaveOneAsync()` adja át a `_service.ApplyAsync()` szolgáltatásnak, 60 másodperces kapcsolt megszakítási kerettel.

Siker esetén `IsApplied = true`, a rutin lezárul. Ha a szolgáltatás sikeresen visszatért, az utána érkező megszakítás nem írja át kudarccá a már elmentett eredményt. Bizonytalan commit-kimenetelnél `RoutineCommitUncertainException` → `MarkFinished()`: a felület újratöltést vár, nem kínál vak ismétlést. Szokásos hiba vagy megszakítás után a tesztigazolás érvényét veszti.

A sorozat nem egyetlen, minden rutint átfogó tranzakció. A korábban sikeresen mentett rutinokat egy későbbi rutin hibája nem vonja vissza. A főablak mentés közben nem enged kapcsolatváltást vagy kapcsolatelfelejtést.

## 5. Tervek, megállapítások és megjelenítési állapot

A [QueryPlansViewModel.Set](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QueryPlansViewModel.cs) cseréli a tervforrást és visszaállítja a kijelölést. A `QueryPlansView.xaml` a `HasSinglePlan` / `HasComparison` alapján választ az egyes gráf és az összehasonlító nézet között.

A [PlanGraphView.Refresh](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Controls/PlanGraphView.xaml.cs) elmenti a régi nézetállapotot, majd az új tervhez visszaállítja a kijelölést, összecsukott ágakat, nagyítást és görgetést. A `ConditionalWeakTable` csak addig tartja a nézetállapotot, amíg maga a terv is használatban van.

`Draw()` → `PlanGraph.Build()` kiszámított elrendezése → Canvas-élek és csomópontkártyák. Kattintás → `Select()` → `SelectedNode` frissítése a kötés megtartásával → `NodeChosen` esemény. A [PlanNodeDetailsBuilder.Fill](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Controls/PlanNodeDetailsBuilder.cs) a `PlanOperatorGuide` általános leírását, a konkrét csomópont megállapításait és mért mezőit mutatja. Nem keres önkényes párt a másik tervben.

A [PlanComparisonView.RefreshResults](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/PlanComparisonView.xaml.cs) az összetartozó tervpárból `PlanComparisonPresentation` modellt készít. A változásleírásra kattintás a hozzá ténylegesen rendelt csomópontokat emeli ki. A `FocusComparisonNodes()` szükség esetén kibontja azok őseit és a célhoz görget. A görgetés `Dispatcher.BeginInvoke` után történik, mert előbb létre kell jönnie a WPF-elrendezésnek.

A [DiagnosticsViewModel](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/DiagnosticsViewModel.cs) a SQL-, terv- és kombinált találatokat közös kártyákká alakítja. A cikkmegnyitó és tervre ugró visszahívások csak a még aktuális találatot és annak saját csomópontját használják.

## 6. Offline elemzés

Az [OfflineAnalysisViewModel](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/OfflineAnalysisViewModel.cs) fájlolvasót és elemzési munkafolyamatot kap, adatbázis-kapcsolatot nem. A JSON és az opcionális SQL külön bemenet.

1. `LoadJsonAsync()` → `_workflow.ParsePlans()` → `Plans`. Egyetlen terv automatikusan kijelölhető. A módleírás a JSON mért és becsült mezőiből származik.
2. `LoadSqlAsync()` → `_workflow.ParseSql()` → `Statements`. Egyetlen utasításnál ez is automatikusan kijelölhető.
3. Ha SQL is van, a felhasználónak a `PairConfirmed` mezővel meg kell erősítenie a terv és utasítás összetartozását. A program nem tudja pusztán a két fájl alapján bizonyítani ezt.
4. `AnalyzeAsync()` → `AnalyzeSelectionAsync()`. SQL nélkül `AnalyzePlansAsync()` tervmegfigyeléseket ad. SQL-lel az `AnalyzeSqlAsync()` és `Combine()` a kiválasztott utasításhoz kapcsolja a megállapításokat.
5. `SuggestSqlAsync()` a közös átírómotort adatbázis-metaadat nélkül futtatja, csak SELECT-re. Az offline javaslat nincs megmérve.
6. A [InitializeOfflineAnalysis visszahívása](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.Offline.cs) megszakítja a korábbi élő publikálást, offline forrással frissíti a munkaterületet, terveket és megállapításokat. Az offline javaslatkártyák nem kínálnak élő mérési gombot.

Bármely bemenet vagy párosítás változása `Invalidate()` útján visszavonja a korábbi párosítás megerősítését és eredményét. Az SQL- és JSON-betöltés saját kérésazonosítója miatt egy késői régi fájlolvasás nem írhatja felül az új választást.

## 7. Előzmények, export, kapcsolat és beállítások

### Előzmények

A [QuickHistoryViewModel](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickHistoryViewModel.cs) `_gate` szemaforral sorosítja a fájlműveleteket. A függő műveletek száma adja az `IsBusy` állapotot. `LoadAsync()` a felhasználói beállításból meghatározza a mappát, majd az `AnalysisHistoryService` betölti az állományokat. A hibás bejegyzések külön hibajegyzékbe kerülnek.

`SaveCurrentAsync()` kézi, `RecordAnalysisAsync()` beállításfüggő automatikus mentést indít. A pillanatkép még az első várakozás előtt készül, így a mentés közben megváltozott képernyő nem cseréli ki a mentendő elemzést. Az `IncludeSources` / beállítás dönti el az SQL- és JSON-források megőrzését.

`OpenSelectedAsync()` újraolvassa és azonosítja a kiválasztott állományt → [QuickOptimizationViewModel.OpenHistory](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.History.cs) → `HistorySnapshot.Restore()` → archív elemzés publikálása. Ez nem futtat adatbázis-kérést és nem írja át az élő SQL-szerkesztőt.

A törlés a megerősítés előtt rögzített bejegyzéslistára vonatkozik. A közben létrejött új előzményt nem törli. PDF-exportnál a főablak fájlválasztót nyit, majd `PdfService.SaveHistoryToPdf()` készíti a dokumentumot.

### SQL- és JSON-export

- [QuickOptimizationSuggestionViewModel.SaveSqlFromDialogAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationSuggestionViewModel.Export.cs) → `SaveSqlAsync()` → `SqlDisplayFormatter.Format()` → `AtomicFileWriter`. A formázás a mentett megjelenítési szövegre vonatkozik, nem írja át a javaslat modelljét.
- [QueryPlansView.SaveJson_Click](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/QueryPlansView.xaml.cs) először a `PrepareJsonExport()` metódussal rögzíti a forrást, és csak utána nyit fájlválasztót. A [SaveJsonAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QueryPlansViewModel.Export.cs) ellenőrzi az EXPLAIN JSON szerkezetét, majd atomikusan menti. Közben lecserélt tervhez nem ír sikerüzenetet.

### Kapcsolat és profilok

A főablak `ConfigureConnection_Click()` metódusa a közös [DatabaseSession](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Services/DatabaseSession.cs) példánnyal hozza létre a [DatabaseConnectionViewModel](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/DatabaseConnectionViewModel.cs) modellt és a kapcsolatablakot.

A mentett profil, a szerkesztett mezők és az aktív kapcsolat három külön állapot. `LoadProfilesAsync()` betölt, nem aktivál automatikusan. `SaveProfileAsync()` a profil adatait menti, jelszót nem. A jelszó a `PasswordBox` vezérlőből közvetlenül kerül a teszthívásba; profilváltás és ablakbezárás törli a mezőt.

`DatabaseConnectionWindow.RunConnectionActionAsync()` ellenőrzi a bevitelt és az esetleges TLS-figyelmeztetést. `TestConnectionAsync()` csak tesztel; `UseConnectionAsync()` sikeres teszt után a `CheckConnectionAsync()` útján `DatabaseSession.Set()` hívással aktivál. A session a kapcsolat másolatát és a jelszót memóriában tartja, a `Version` változásával érvényteleníti a régi kéréseket. A kapcsolat elfelejtése nem törli a mentett profilfájlt.

### Beállítások

A [SettingsWindow_Loaded](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/SettingsWindow.xaml.cs) a `UserSettingsService.LoadAsync()` eredményét teszi a `DataContext`-be; csak ezután enged szerkesztést. `SaveButton_Click()` teljes előzményútvonalat ellenőriz és ment. `ResetButton_Click()` megerősítés után biztonsági másolattal állítja vissza az alapértékeket, az előzményfájlok megmaradnak. A `_closed` jelző miatt a késői betöltési/mentési folytatás nem érinti a bezárt ablakot.

## 8. Tudástár és gyakorlótér

A beágyazott [SqlKnowledgeViewModel.Filter](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/SqlKnowledgeViewModel.cs) a `SqlKnowledgeCatalog` helyi cikkeit szűri szöveg, témakör, szabálycsalád, alkalmazási mód és offline elérhetőség szerint. A XAML `CollectionViewSource` a szűrt listát témakörönként csoportosítja. `OpenRule()` szabályazonosítóból cikket keres, `OpenArticle()` belső cikknavigációt végez, `Back()` az előző cikkre lép.

A [KnowledgeTextBlock.Changed](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Controls/KnowledgeTextBlock.cs) a saját egyszerű szövegjelölést bontja részekre. Csak létező helyi cikkazonosító lesz kattintható link; nem HTML-megjelenítő. A cikkkérés buborékoló WPF-eseményként jut a befogadó nézethez.

A részletes példatár a [KnowledgeWindowService.Open](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Services/KnowledgeWindowService.cs) útján új vagy már nyitott `KnowledgeWindow` ablakban jelenik meg. A `KnowledgeViewModel` a helyi `KnowledgeCatalog` cikkeit és példáit kezeli. `RenderVisual()` a példa típusától függően idővonalat, becslési sávokat vagy mérőszámokat rajzol. Ezek szerkesztett szemléltetések; nincs mögöttük SQL-végrehajtás. A külső forráslinket `OpenSource()` csak HTTPS-címként nyitja böngészőben.

A [PracticeView](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Views/PracticeView.xaml.cs) saját [PracticeViewModel](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/PracticeViewModel.cs) példányt tart. `Reset()` új `PracticeSession`-t készít; `OnCurrentChanged()` a feladat helyi mintatervét `PlanNode`-fává és válaszlehetőségekké alakítja.

Tervkattintás → `PracticeView.ChooseNode()` → `UpdateRaw()` megmutatja a nyers EXPLAIN-mezőket → `PracticeViewModel.ChooseNode()` a mintaterv csomópontját stabil faútvonallal válaszpiszkozatba menti. A másik, összehasonlító terv kattintása adatmegtekintés, nem válaszválasztás. `Submit()` → `PracticeSession.Submit()` értékel. Gyakorlómódban azonnali visszajelzés jár; tudáspróbában a rögzített első válaszok és a lezárási szabályok határozzák meg az értékelést. `Hint()` jelzi a támpont felhasználását. `Finish()` a munkamenetet zárja és felépíti az eredménylistát.

A gyakorló gráf `IsExercise = true` beállítása elrejti a megoldást eláruló általános magyarázatokat. Az újrakezdés és az alkalmazásbezárás a folyamatban lévő eredmény elvesztése előtt megerősítést kér. A gyakorlás nem igényel adatbázis-kapcsolatot.

## 9. Megszakítás, verziók és navigáció

A `CancellationToken` és a verzióellenőrzés eltérő feladatot lát el. A token leállítást kér a szolgáltatástól. A verziók megakadályozzák, hogy egy mégis visszatérő régi művelet az új felületre publikáljon.

| Jelző | Mitől változik? | Mit véd? |
| --- | --- | --- |
| `_sqlVersion` | SQL-szerkesztés / új bemenet | Régi SQL elemzése vagy mérése ne írja felül az újat |
| `_sqlFileLoad` | Új fájlbetöltési kérés | A betöltések befejezési sorrendje ne cserélje fel a forrásokat |
| `_workspaceRevision` | Megjelenítési forrás cseréje | Élő, offline és archív eredmények ne keveredjenek |
| `DatabaseSession.Version` | Aktív kapcsolat beállítása / elfelejtése | Másik adatbázishoz tartozó eredmény ne legyen aktuális |
| `RoutineBatch._revision` | Rutinos munkamenet érvénytelenítése | Régi katalógus-/előkészítési válasz ne kerüljön új listába |
| `RoutineOptimizationItemViewModel.Revision` és kérés-fingerprint | Esetek vagy paraméterek módosítása | Régi teszt ne engedélyezzen új bemenethez mentést |
| `_navigationRevision` | Főfül váltása | Befejeződő háttérművelet ne rántsa el a felhasználó új oldalát |

Az [OperationProgress](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Services/OperationProgress.cs) a létrehozáskor rögzített szinkronizációs környezetben jelzi az állapotot. Lezárás után a már sorba állított jelzést is eldobja, így egy régi részállapot nem írhatja felül a kész eredmény feliratát.

A [navigációs rész](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickOptimizationViewModel.Navigation.cs) `ScreenLocation` állapotokat tart a visszalépési veremben. A tudástári szűréseket és cikket is megőrzi. A `GoBack()` visszaállítás közben nem készít új történeti bejegyzést.

## 10. Hibakeresési útvonalak Visual Studióban

### Előkészítés és léptetés

A Windowsos indítható projekt a `SqlPlanVisualizer.Desktop`. Debug konfigurációban indítsd, és először az alábbi folyamatok közül csak egynek a töréspontjait engedélyezd. A Visual Studio **Function Breakpoint** mezőjében megadható a teljes osztály- és metódusnév; túlterhelés vagy generált kód esetén egyszerűbb a metódus első végrehajtható sorára kattintani.

- **F10**: a hívás végrehajtása, a hívott belsejének kihagyásával. Jó a kötésből érkező állapot ellenőrzéséhez.
- **F11**: belépés saját szolgáltatásba. A fájlválasztó, WPF és CommunityToolkit belsejét általában nem szükséges végigléptetni.
- **Shift+F11**: vissza a hívóhoz. **F5**: a következő töréspontig futtatás.
- `await` esetén tegyél külön töréspontot a hívás elé és az utána következő első sorra. A köztes adatbázis-/fájlvárakozás alatt a UI-szál felszabadul; a folytatáskor a token és a rögzített verziók is ellenőrzendők.
- A tulajdonság-gettereket a WPF gyakran újraolvassa. Egy getterre tett töréspont sok megállást okoz; először a settert, a publikáló metódust és az `OnPropertyChanged` környékét vizsgáld.
- Ha kivétel nélkül nincs eredmény, az `await` utáni `Current()`, `CanPublishAnalysis()` vagy `ReferenceEquals()` feltétel lehet a döntő. Ellenőrizd, melyik verzió tér el; az elavult válasz eldobása lehet szándékos működés.

### Indítás, kapcsolat és konfiguráció

| Töréspont | Kiváltó művelet | Mit nézz? | Elvárt állapot |
| --- | --- | --- | --- |
| `AppSettingsLoader.Load` | Alkalmazás indítása | `path`, `settings`, szabályküszöbök | A futtatási könyvtár konfigurációja betöltődik |
| `OptimizationServiceFactory.Create` | Indítás folytatása | `analysis`, `comparison`, `measurement`, `routines` | A főmodell ugyanazokat a megosztott szolgáltatásokat kapja |
| `DatabaseConnectionWindow.RunConnectionActionAsync` | Kapcsolat tesztelése / használata | `useConnection`, portvalidáció, token | Teszt és aktiválás külön ág |
| `DatabaseConnectionViewModel.CheckConnectionAsync` | Kapcsolatgomb | Beállításpéldány, szolgáltatás eredménye, `useConnection` | Csak sikeres aktiválás után történik sessionváltás |
| `DatabaseSession.Set` | Sikeres „Kapcsolat használata” | `Version`, másolt opciók | Verzió nő; visszatérés után a főablak frissíti a gombokat |

A jelszót ne másold ki diagnosztikai jegyzetbe, képernyőképbe vagy naplóba. A hibakereséshez rendszerint a nem titkos kapcsolati mezők és a kivételtípus elegendő.

### SQL-elemzés és mérés

| Sorrend / töréspont | UI-művelet és megfigyelés |
| --- | --- |
| 1. `QuickOptimizationViewModel.ResetForNewSql` | Illessz be SELECT-et. `_sqlVersion` változzon, a régi kártyák ürüljenek. |
| 2. `QuickOptimizationViewModel.AnalyzeSqlCoreAsync` | Indíts elemzést. Nézd a rögzített `sql`, verziók, kapcsolat és token értékét. |
| 3. Az `_workflow.AnalyzeSqlAsync()` utáni sor | `Summary.IsSuccess`, `Statements.Count`, `StatementType` és `Findings` mutatja, mi jut az átírómotorhoz. |
| 4. `PublishRewriteSuggestions` | Nézd a javaslatok eredeti/javasolt SQL-jét és lépéseit; `SuggestionCards` ugyanannyi kártyát kapjon. |
| 5. `MeasureCoreAsync` | A kártya mérését indítva a `card`, `_measuringCard`, mintapárszám és kapcsolat egyezzen. Innen F11-gyel a `QuickOptimizationMeasurementService.MeasureAsync()` követhető. |
| 6. `QuickOptimizationSuggestionViewModel.Comparison` setter | A szolgáltatás visszatérte után `Execution.ResultCheck`, `Benchmark.Samples` és a mediánok ellenőrizhetők. |
| 7. `QuickOptimizationViewModel.ViewComparison` | `Plans` és `Diagnostics` ugyanazt a tervpárt kapja. |
| 8. `PlanGraphView.Refresh`, majd `Draw` | A `Result.Pair.Plan.Root` és a kiszámolt `_graph.Nodes` kerül a Canvasra. |

Megszakítási próba: állj meg egy adatbázis-hívás előtt, folytasd, majd használd a Megszakítás gombot. A token legyen jelzett; a `finally` ág engedje el a foglaltságot. Hosszabb mérésnél a debuggerben töltött idő beleszólhat az időkorlátba és a mérési eredménybe, ezért teljesítményt külön, töréspontok nélkül ellenőrizz.

### Háromlépéses rutinvizsgálat

| Töréspont | Mit indíts? | Mit vizsgálj? |
| --- | --- | --- |
| `RoutineBatchViewModel.ScanAsync` | Keresés az 1. lépésben | Szűrők, `Candidates`; a SELECT-mérés még nem hívódik |
| `PrepareSelectedAsync` | Néhány rutin kijelölése, előkészítés | Rögzített kijelölés, definíció, `plan.HasChanges`, `plan.CanTest`, `Items` / `Skipped` |
| `SuggestItemAsync` és `ApplySuggestions` | Hiányos esethez mintajavaslat | Paraméterek sorrendje, meglévő értékek, `item.Revision`; a kézi érték maradjon meg |
| `TestOneAsync` | Egyedi vagy összes kijelölt vizsgálata | `SnapshotCases()`, `RoutineTestRequest`, fingerprint és riport |
| `RoutineOptimizationItemViewModel.Report` setter | Mérési visszatérés | `CanApply`, `_reportMatchesInputs`, `TestResults`, `CanSaveVerified` |
| `InvalidateInputs` | Sikeres mérés után egy paraméter szerkesztése | `Revision` nő, riport és menthetőség megszűnik |
| `RoutineBatchView.Preview_Click` / `RoutineDefinitionView.Refresh` | Teljes előnézet | Az eredeti és javasolt definícióhoz tartozó `Display` és kiemelési szakaszok |
| `OpenRoutinePlansAsync` | Mért tervek megnyitása | A meglévő riport SQL/JSON forrásai; ne legyen új mérési szolgáltatáshívás |
| `SaveSelectedAsync`, majd `SaveOneAsync` | 3. lépésben kijelöltek mentése | A rögzített riportpéldány és revízió egyezzen; csak menthető elem jusson az `ApplyAsync()` hívásig |
| `MarkFinished` | Bizonytalan commit-kimenet teszteszközzel előidézve | Újratöltésig nincs ismételt mentési lehetőség |

A tényleges rutindefiníció-mentéshez saját tesztadatbázist használj. A mentés hívásába F11-gyel belépve a `RoutineOptimizationService.ApplyAsync()` az infrastruktúra-réteg további ellenőrzéseihez vezet. A Desktop `CanSaveVerified` értéke a gombot vezérli, nem helyettesíti a szolgáltatás ellenőrzéseit.

### Offline, előzmények és export

| Töréspont | Kiváltó művelet | Elvárt megfigyelés |
| --- | --- | --- |
| `OfflineAnalysisViewModel.LoadJsonAsync` / `LoadSqlAsync` | Összetartozó mintafájlok betöltése | `Plans`, `Statements`, kiválasztott elemek; SQL-lel párosítás-megerősítés szükséges |
| `AnalyzeSelectionAsync` | Offline elemzés | SQL nélkül csak tervág; SQL-lel elemzés + `Combine()` + helyi átírás |
| `OfflineAnalysisViewModel.Invalidate` | Bemenetcsere | Párosítás és korábbi eredmény érvénytelen lesz |
| `QuickHistoryViewModel.SaveCurrentAsync` / `RecordAnalysisAsync` | Kézi mentés / automatikus mentést kiváltó elemzés | Pillanatkép még az első `await` előtt, helyes forrásmegőrzési opció |
| `QuickHistoryViewModel.OpenSelectedAsync`, majd `QuickOptimizationViewModel.OpenHistory` | Archív bejegyzés megnyitása | Azonosított fájl, visszaállított elemzés; nincs DB-hívás és SQL-szerkesztőcsere |
| `QueryPlansViewModel.PrepareJsonExport`, majd `SaveJsonAsync` | Terv mentése | Fájlválasztás előtti pillanatkép és exportrevízió |
| `QuickOptimizationSuggestionViewModel.SaveSqlAsync` | SQL letöltése | Formázott kimenet, változatlan `Suggestion` |
| `SettingsWindow.SettingsWindow_Loaded` / `SaveButton_Click` | Beállításablak | Sikeres betöltés előtt nincs szerkesztés; mentés után a főablak újraolvassa a beállításokat |

### Tudástár és gyakorlás

| Töréspont | Kiváltó művelet | Elvárt megfigyelés |
| --- | --- | --- |
| `SqlKnowledgeViewModel.Filter` | Keresés vagy témakörszűrés | Katalógusból képzett `Articles`, nincs fájl-/DB-kérés |
| `SqlKnowledgeViewModel.OpenArticle` | Belső cikklink | Feloldott szűrők, kiválasztott cikk, visszalépési állapot |
| `KnowledgeWindow.RenderVisual` | Részletes példa váltása | A `SelectedExample.Visual` választ helyi ábrát |
| `PracticeViewModel.OnCurrentChanged` | Feladatválasztás | A mintaterv és a válaszlehetőségek az adott feladathoz tartoznak |
| `PracticeView.UpdateRaw`, majd `PracticeViewModel.ChooseNode` | Mintaterv csomópontjára kattintás | A nyers mezők megjelennek; a piszkozat a megfelelő faútvonalat kapja |
| `PracticeViewModel.Submit`, majd `PracticeSession.Submit` | Válasz ellenőrzése | Az értékelés a rögzített válaszhoz tartozik, nem pusztán a látható kijelöléshez |
| `PracticeViewModel.Finish` | Lezárás | `Session.IsFinished`, eredménylista, az első válaszokon alapuló összesítés |

### Ha a szolgáltatás jó eredményt ad, de a képernyő nem változik

1. Ellenőrizd az `await` utáni aktuálisság-feltételt: helyes-e a SQL-, kapcsolat-, munkaterület- és elemverzió?
2. Nézd meg, valóban a képernyőhöz kötött nézetmodell-példány tulajdonsága változott-e.
3. Állj meg a setterben / `OnPropertyChanged` hívásnál. A származtatott felirat is kap-e értesítést?
4. Vizsgáld a XAML `DataContext`, `RelativeSource`, `Visibility` és `IsEnabled` kötéseit. Egy rutinsablon belsejében a DataContext már nem a fő nézetmodell.
5. A Visual Studio Output ablakában keress WPF binding hibát. Ez nem feltétlenül dob C# kivételt.
6. Canvas- vagy görgetési hibánál a `PlanGraphView.Draw`, `Select`, `Fit` és a `Dispatcher.BeginInvoke` folytatása segít elkülöníteni a jó adathoz tartozó rossz elrendezést.
