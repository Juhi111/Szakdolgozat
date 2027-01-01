# Beállítások, előzmények, export és diagnosztika

Ez az útmutató azt követi, hogyan jut az aktuális elemzés vagy beállítás a memóriából fájlba, majd vissza a felületre. A működés központja az [Infrastructure/FileSystem](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem) könyvtár; a felületi parancsokat a Desktop ViewModeljei és ablakai indítják.

## Melyik fájl hol található?

A program a .NET `Environment.SpecialFolder.LocalApplicationData` könyvtárát használja. Windows alatt ezt a Fájlkezelő címsorába írt `%LOCALAPPDATA%\SqlPlanVisualizer` útvonallal éred el. A tesztek ettől eltérő, ideiglenes teljes útvonalat adhatnak a konstruktoroknak.

| Adat | Alapértelmezett hely | Kezelő |
| --- | --- | --- |
| Felhasználói beállítások | `%LOCALAPPDATA%\SqlPlanVisualizer\user-settings.json` | `UserSettingsService` |
| Kapcsolati profilok | `%LOCALAPPDATA%\SqlPlanVisualizer\database-connections.json` | `DatabaseConnectionProfileService` |
| Elemzési előzmények | `%LOCALAPPDATA%\SqlPlanVisualizer\History\<yyyyMMdd_HHmmss_fff>_<GUID>.json` | `AnalysisHistoryService` |
| Technikai hibanapló | `%LOCALAPPDATA%\SqlPlanVisualizer\Diagnostics\diagnostic-YYYY-MM-DD.jsonl` | `DiagnosticLog` |
| Beállítás-visszaállítás biztonsági másolata | `user-settings.json.<GUID>.bak`, az eredeti mellett | `UserSettingsService.ResetAsync` |
| SQL, terv-JSON, PDF export | A mentési ablakban kiválasztott fájl | Export ViewModel + `AtomicFileWriter` vagy `PdfService` |

Az előzmények mappája a felhasználói beállításból módosítható. A technikai napló ettől független helyre kerül. A dátumozott napló UTC-napot használ, így éjfél körül a helyi naptári naphoz képest eltérő nevű fájl is lehet aktuális.

## Beállítások és kapcsolati profilok

A [UserSettingsService.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/UserSettingsService.cs) `LoadAsync` metódusa hiányzó fájlnál alapértékeket ad: az automatikus előzménymentés és a források mentése kikapcsolt. Hiányzó előzménymappa-mezőnél az alapértelmezett mappát használja. Hibás JSON-t nem tekint sikeres beállításbetöltésnek.

`SaveAsync` sorosítja a `UserSettings` modellt, létrehozza a szülőmappát, és az atomi fájlírót hívja. `ResetAsync` előbb másolatot készít a meglévő fájlról, utána ment alapbeállítást. Ha a másolat készítése nem sikerül, nem írja felül az eredetit. Az előzményfájlokat a reset nem törli.

A [DatabaseConnectionProfileService.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/DatabaseConnectionProfileService.cs) külön adatfolyam. Egy profil neve, GUID-azonosítója és `DatabaseConnectionOptions` másolata kerül a verziózott JSON-ba; **jelszót nem fogad és nem tárol**. A JSON-olvasó az ismeretlen mezőket is elutasítja. A `Validate` ellenőrzi a kötelező kapcsolatmezőket, portot és TLS-módot, de nem kapcsolódik az adatbázishoz.

`SaveAsync` az első `await` előtt másolja a profilt. A `SemaphoreSlim` egy szolgáltatáspéldányon belül sorosítja az olvasás–módosítás–írás ciklust, így a mentés és törlés nem írja felül egymást. A név kis- és nagybetűtől függetlenül egyedi, a módosítás azonosító szerint történik. `DeleteAsync` csak ténylegesen törölt elem után írja újra a fájlt. A zárolás nem több alkalmazáspéldány közötti fájlzár.

## Miért írunk először ideiglenes fájlba?

Az [AtomicFileWriter.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/AtomicFileWriter.cs) közös írási pont:

1. `Paths` teljes célútvonalat vár, és ugyanabban a mappában készít egyedi `.sqlplan-<GUID>.tmp` nevet.
2. A `WriteAsync` kizárólagosan létrehozza az ideiglenes fájlt, és a kapott callback beleír. `WriteTextAsync` UTF-8 szöveget ír BOM nélkül.
3. Az író és a stream lezárása után még ellenőrzi a megszakítást.
4. `File.Move(..., overwrite)` cseréli a kész célfájlt. Előzménymentésnél új fájlt várunk, beállításnál és exportnál a cél felülírható.
5. A `finally` ág eltakarítja a megmaradt ideiglenes fájlt. Takarítási hiba nem fedheti el az eredeti írási hibát.

A PDF-generáláshoz szinkron `Write` változat tartozik, ugyanilyen elvvel. A megoldás azt kerüli el, hogy egy megszakadt sorosítás félkész JSON-t vagy PDF-et hagyjon a korábban jó célfájl helyén. A célmappa létrehozását a hívó végzi, ahol ez a művelet része; az exportnál a kiválasztott célmappa használhatósága is számít.

## Elemzésből előzmény

A kézi és automatikus mentést a [QuickHistoryViewModel.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/ViewModels/QuickHistoryViewModel.cs) szervezi. `Configure` callbackekkel kapcsolja hozzá az aktuális munkaterület pillanatképét, a visszanyitást, PDF-exportot és törlési megerősítést. Az Infrastructure nem olvassa ki közvetlenül a felületet.

**Kézi mentés:** `SaveCurrentAsync` már a kattintáskor elkéri a pillanatképet, majd a sorosított fájlműveletben újraolvassa a mentési mappát, és `SaveEntryAsync`-ra delegál. Ezután az új `LoadedHistoryEntry` bekerül a megjelenített, időrendbe rendezett listába.

**Automatikus mentés:** `RecordAnalysisAsync` sikeres új elemzés/mérés után kap hívást. Előbb rögzíti az aktuális eredményt, majd beolvassa a beállításokat. Kikapcsolt `SaveAnalysisHistory` mellett nem ír fájlt; kikapcsolt `IncludeSourceFiles` mellett a leválasztott másolaton eltávolítja a forrásszövegeket. Korábbi előzmény puszta megnyitása nem új elemzés és nem indít újramérést.

A [HistorySnapshot.Capture](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/HistorySnapshot.cs) feladata, hogy a futó objektumgráfból menthető adatot készítsen:

- Az elemzés megfigyelései, időadatai, tervforrása és metaadat-értékelése átkerülnek az előzménymodellbe.
- A tervfa saját másolatot kap. A kiegészítő JSON-mezők `JsonElement.Clone` hívással kerülnek át, így nem függnek egy már lezárt JSON-dokumentumtól.
- Összehasonlításnál az eredeti és javasolt elemzés, az átírási lánc, az eredményellenőrzés és a benchmark mintái is menthetők.
- A források nélküli változatból `RemoveSources` rekurzívan törli az SQL-t, a nyers EXPLAIN JSON-t és a tervben lévő kifejezésszövegeket. A számadatok, megfigyelések és engedélyezett leíró mezők megmaradnak.
- A javaslat másolata nem őrzi meg az élő `MetadataRequirement` engedélyezési állapotát. Egy előzmény nem helyettesíti a friss adatbázis-ellenőrzést vagy a rutinmentéshez tartozó sikeres jelentést.

A források kihagyása nem teljes anonimizálás: például objektumnevek, eredetleírás és szöveges megfigyelések továbbra is szerepelhetnek a mentett összefoglalóban. A kapcsolati jelszó nem része ennek a modellnek.

A [AnalysisHistoryService.SaveAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/AnalysisHistoryService.cs) új, UTC-időbélyeggel és GUID-dal megkülönböztetett JSON-fájlba ír. A formátum jelenlegi verziója 1. Az előzménymodell feladata a hordozható adat, a fájlszolgáltatásé az útvonal, sorosítás és tárolás.

## Előzményből ismét megjeleníthető elemzés

`AnalysisHistoryService.LoadAllAsync` az adott mappa közvetlen `.json` fájljait olvassa, és a jó fájlokat dátum szerint rendezi. Fájlonkénti IO-, jogosultsági vagy JSON-hibát külön listáz, ezért egy sérült fájl mellett a többi előzmény megnyitható.

`LoadAsync` → `ValidateEntry` ellenőrzi a verziót, azonosítókat, a SQL-only/plan-only állapotot, a tervfát, összehasonlítást, mérési mintákat és átírási láncot. A mélységkorlát védi a rekurzív javaslatbejárást; a benchmarknak véges, nem negatív időket és megfelelő köradatokat kell kapnia. Ezek külső JSON-t kezelő ellenőrzések, nem az aktuális adatbázisra vonatkozó igazolások.

`QuickHistoryViewModel.OpenSelectedAsync` a kijelölt fájlt újraolvassa és azonosítja, majd `QuickOptimizationViewModel.OpenHistory` hívja a `HistorySnapshot.Restore` metódust. A visszaállítás:

1. A mentett tervfából új `PlanNode`-objektumok készülnek. Régebbi, megfelelő tartalmú bejegyzésnél a tárolt EXPLAIN JSON is lehet forrás.
2. A tervcsomópontok útvonalai alapján a megfigyelések az új fa megfelelő csomópontjaihoz kapcsolódnak.
3. A két összehasonlított oldal és a `QueryBenchmark` a mentett adatokból épül vissza.
4. Az eredmény offline jelölést kap. Nem indul parseres újraelemzés a teljes SQL-szabálykészlettel, EXPLAIN, metaadatlekérés vagy benchmark.
5. A ViewModel megjeleníti a pillanatképet; az SQL-szerkesztő aktuális tartalmát a visszanyitás nem írja át.

`AnalysisHistoryService.DeleteAsync` törlés előtt ismét visszaolvassa a fájlt, és ellenőrzi a GUID-ot. Így nem töröl egy azóta azonos névre lecserélt, másik bejegyzést. A tömeges törlés a megerősítéskor ismert fájlokat célozza; az időközben újonnan létrejött előzmény nem tartozik a korábbi kijelölésbe.

## SQL-, terv-JSON- és PDF-export

| Kimenet | Hívási lánc | Mit tartalmaz? |
| --- | --- | --- |
| `.sql` | `QuickOptimizationSuggestionViewModel.SaveSqlFromDialogAsync` → `SaveSqlAsync` → `SqlDisplayFormatter.Format` → `AtomicFileWriter.WriteTextAsync` | A javasolt SQL megjelenítéshez formázott változata |
| Terv `.json` | `QueryPlansViewModel.SaveJsonAsync` → `AtomicFileWriter.WriteTextAsync` | A kiválasztott eredeti vagy javasolt terv exportpillanatképe |
| Rövid PDF | Előzmény export callback → `PdfService.SaveHistoryToPdf` → `CreateDocument` → `ComposeCompactComparison` → `SaveDocument` | Megfigyelések és lényegi átírási/mérési összefoglaló |
| Részletes PDF | Ugyanez `includeTechnicalDetails=true` értékkel | Mérési körök, feltételek, tervvázlat és metaadat-bizonyítékok is |

A [SqlDisplayFormatter.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/SqlDisplayFormatter.cs) formázás után szerkezeti egyezést ellenőriz. Ha a formázás nem igazolható, az eredeti szöveget adja vissza. Rutinban a fejléc és törzs külön kezelést kap, a teljes SELECT-ek kiemelésének tartományait pedig a `RoutineDefinitionHighlight` az új megjelenítési szöveghez számítja. A formázás nem új optimalizálási lépés.

A [PdfService.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/PdfService.cs) a QuestPDF-fel épít A4-es, magyar számformátumú dokumentumot. A `CreateDocument` összeállítja a tartalmat, a `GeneratePdf` a tényleges renderelés. A kisebb részek külön fájlba szervezettek:

- [PdfService.Compact.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/PdfService.Compact.cs): rövid összehasonlítás, közös skálájú időábra és megmaradt megfigyelések.
- [PdfService.Comparison.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/PdfService.Comparison.cs): részletes összehasonlítás és iteratívan bejárt tervvázlat.
- [PdfService.IndexAssessment.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/FileSystem/PdfService.IndexAssessment.cs): mentett indexértékelés és bizonyítékai.

A PDF a rögzített elemzésből dolgozik. Az export idején nem kapcsolódik az adatbázishoz. Ha a forrás nem került az előzménybe, hiányjelzés látszik, nem egy később kitalált vagy a szerkesztőből véletlenül odakerült SQL.

## A technikai napló tartalma

A [DiagnosticLog.Write](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/Diagnostics/DiagnosticLog.cs) egy sort ír minden eseményről JSONL formátumban. Ez a fájlnapló nem azonos a felület elemzési megfigyeléseivel vagy a tanulási magyarázatokkal.

| Mező | Jelentés |
| --- | --- |
| `Timestamp` | UTC időpont |
| `Operation` | A hívó művelet neve, például `RewriteExecution.Measure` vagy `RoutineSelect.Measure` |
| `ApplicationVersion` | Az Infrastructure assembly verziója |
| `Context` | Ha van: műveletazonosító, fázis, eltelt idő, keret, kör, teszteset és SELECT sorszám |
| `Errors` | Legfeljebb 8 kivétel a belső kivételláncból |
| `Type`, `HResult`, `SqlState` | A hiba géppel vizsgálható adatai |
| `Frames` | Kivételenként legfeljebb 30 metódusnév, forrásfájl-útvonalak nélkül |

A napló nem ír nyers exception message-et, SQL-t, paraméterértéket vagy kapcsolati adatot. Ezért egy `NpgsqlException` és belső `TimeoutException` bejegyzésből a fázis meghatározható lehet, de az érintett SQL nem rekonstruálható. Debuggerben a megfelelő szolgáltatás aktuális bemenetét kell megnézni.

A `DiagnosticContext` fázis enum; a jelenlegi alap JSON-sorosításban numerikus értékként is megjelenik. A névhez a [DiagnosticContext.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/Diagnostics/DiagnosticContext.cs) definícióját használd. A napi felső méret 2 MiB; íráskor a 14 napnál régebbi dátumú naplókat eltávolítja. A naplózási hiba szándékosan nem dob új kivételt az alkalmazás felé, ezért írási jogosultsági probléma esetén maga a napló hiányozhat.

## Debugger: mentéstől a visszanyitásig

Induláskor válassz egy tesztmappát az előzményekhez, és készíts egy kis SQL-elemzést vagy összehasonlítást. A következő metódusokra tett törésponttal a teljes út végigjárható. A névtér fájlműveleteknél `SqlPlanVisualizer.Infrastructure.FileSystem`, ViewModelnél `SqlPlanVisualizer.Desktop.ViewModels`.

| Lépés és kiváltó művelet | Töréspont | Watch / várt eredmény |
| --- | --- | --- |
| Aktuális elemzés kézi mentése | `QuickHistoryViewModel.SaveCurrentAsync` | `captured`: a kattintáskori eredmény, nem egy később módosult kijelölés |
| Leválasztott előzménymodell | `HistorySnapshot.Capture` | `includeSources`, `result`, `comparison`; külön példányként tárolt tervek és javaslat |
| Források nélküli mentés | `HistorySnapshot.RemoveSources` | SQL/EXPLAIN és kifejezésszövegek eltűnnek, mérőszámok megmaradnak |
| Fájl létrehozása | `AnalysisHistoryService.SaveAsync` | `entry.Id`, `directory`, létrehozott teljes fájlnév |
| Atomi fájlcsere | `AtomicFileWriter.WriteAsync` | Ideiglenes és célút; a cél csak a callback és stream lezárása után cserélődik |
| Lista frissítése | `QuickHistoryViewModel.LoadDirectoryAsync` | `Entries`, `Errors`, megőrzött vagy új kijelölés |
| Előzmény megnyitása | `AnalysisHistoryService.ValidateEntry` | Valós fájlból visszaolvasott modell, megfelelő formátum és minták |
| Objektumok visszaépítése | `HistorySnapshot.RestoreAnalysis` | Új tervfa, csomópontokhoz kapcsolt megfigyelések, offline állapot |
| Felületi megjelenés | `QuickOptimizationViewModel.OpenHistory` | A mentett elemzés jelenik meg, a szerkesztő SQL-je megmarad |

A `RestoreAnalysis` és `CaptureAnalysis` private metódusoknál forrásbeli töréspontot használj. Az automatikus mentés útját `RecordAnalysisAsync`-nál kezdd: kapcsold be a funkciót, végezz egy új elemzést, majd figyeld, hogy a beállítás kiolvasása után valóban a korábban rögzített pillanatkép íródik-e ki.

### Beállítás és profil

1. Nyisd meg a beállításokat, módosítsd a tesztelőzménymappát, ments. Töréspont: `UserSettingsService.SaveAsync`; Watch: `settings`, `settingsPath`, `json`.
2. Újraolvasásnál `LoadAsync`-ban ellenőrizd a modellt. Hiányzó fájl esetén a `CreateDefaultSettings` ágba lép.
3. Hozz létre egy tesztkapcsolati profilt. Töréspont: `DatabaseConnectionProfileService.SaveAsync`, majd `WriteAsync`. A `snapshot.Options` ne tartalmazzon jelszót; nézd meg a kész JSON-t is.
4. Azonos nevű másik profilnál az egyediség-ellenőrzés lépjen működésbe. A kapcsolat tesztelése külön szolgáltatás; a fájl sikeres mentése nem bizonyít kapcsolódási sikert.

### SQL, JSON és PDF

SQL-exportnál állj meg a `QuickOptimizationSuggestionViewModel.SaveSqlAsync`, majd `SqlDisplayFormatter.Format` és `AtomicFileWriter.WriteTextAsync` pontokon. Hasonlítsd össze a javaslat eredeti szövegét és a fájlba kerülő `sql` változót: a megjelenítési formázás ne írja át magát a javaslatmodellt.

Tervexportnál `QueryPlansViewModel.SaveJsonAsync` bemenetében nézd az `export` pillanatképet. Válts kijelölést egy másik tervre, és külön figyeld, hogy az elindított export melyik adatot kapta; ne a későbbi felületi kiválasztásból következtess.

PDF-exportnál `PdfService.SaveHistoryToPdf` → `CreateDocument` → `SaveDocument` sorrendben haladj. A rövid és részletes változat külön ág: a `includeTechnicalDetails` kapcsolót nézd. A `Document.Create` belseje a renderelés részeként is kiértékelődhet, ezért tartalmi hibánál a callback belsejébe is érdemes töréspontot tenni. Sikeres generálás után valóban nyisd meg a PDF-et: a lapozást, hosszú SQL sortörését és megfigyelések olvashatóságát a modellvizsgálat nem mutatja meg.

### Hibaágak és napló

Egy előzményfájl **másolatát** tedd hibás JSON-ná a tesztmappában, majd frissítsd a listát. `LoadAllAsync`-nál a sérült fájl az `Errors` listába kerüljön, a többi maradjon megnyitható. Érvénytelen mérési idővel a `ValidateSamples`, hibás tervcsomóponttal a `ValidatePlan` ág vizsgálható.

Írási hibát ideiglenes tesztmappában vagy az `AtomicFileWriterTests` célzott tesztjével vizsgálj. `CleanUp` után ne maradjon félkész célfájl; meglévő jó cél esetén az maradjon meg, ha a callback a végső csere előtt hibázott. A termelési előzményeket ehhez nem kell módosítani.

Naplózáshoz egy hibás tesztkapcsolatot vagy kontrollált tesztkivételt használj. `DiagnosticLog.Write`-nál figyeld az `operation`, `context`, `errors` és `line` értéket. Ellenőrizd, hogy a JSON sorban a technikai típus/fázis látható, az SQL és jelszó nem. A napló szándékosan lenyelt fájlhibájához az Exception Settings ablakban átmenetileg kapcsold be az IO-kivétel dobáskori megállítását, különben csak azt látod, hogy nem keletkezett fájl.

Célzott debugtesztek: [HistorySnapshotTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/FileSystemTests/HistorySnapshotTests.cs), [AnalysisHistoryServiceTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/FileSystemTests/AnalysisHistoryServiceTests.cs), [AtomicFileWriterTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/FileSystemTests/AtomicFileWriterTests.cs), [PdfServiceTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/FileSystemTests/PdfServiceTests.cs), [PdfComparisonTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/FileSystemTests/PdfComparisonTests.cs), [DiagnosticLogTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/DiagnosticLogTests.cs). Az adatbázisos hívásláncok külön az [adatbázis- és rutinútmutatóban](adatbazis-es-rutinok.md) találhatók.
