# Adatbázis, SQL-mérés és rutinmódosítás

Ez az útmutató az Infrastructure réteg adatbázisos működését követi. A példákban a metódusnevek töréspontként is használhatók: Visual Studióban a **Debug → New Breakpoint → Function Breakpoint** mezőbe az `Osztály.Metódus` nevet írd; ha a név nem egyértelmű, egészítsd ki a névtérrel. A fő névtér `SqlPlanVisualizer.Infrastructure.PostgreSql`. Az aszinkron metódusoknál a valódi metódus első végrehajtható sorára tett töréspont egyszerűbb lehet.

## Hol indulnak az adatbázisos műveletek?

A [OptimizationServiceFactory.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Desktop/Services/OptimizationServiceFactory.cs) köti össze a felületet az elemző, átíró, mérő és rutinszolgáltatásokkal. A szolgáltatások nem kezelnek WPF-vezérlőket; modelleket és állapotüzeneteket adnak vissza a ViewModelnek.

| Felületi művelet | ViewModel belépési pont | Infrastrukturális belépési pont | Eredmény |
| --- | --- | --- | --- |
| Tényleges terv lekérése | `QuickOptimizationViewModel.FetchPlanCoreAsync` | `ExecutionPlanAnalysisService.FetchActualAsync` | SQL-hez párosított, mért terv és megfigyelések |
| Javasolt SQL mérése | Az optimalizálási munkafolyamat mérési lépése | `QuickOptimizationMeasurementService.MeasureAsync` | `SqlRewriteComparison`, eredményellenőrzéssel és mérési mintákkal |
| Rutinok keresése | `RoutineBatchViewModel.ScanAsync` | `PostgreSqlRoutineCatalogService.SearchAsync` | A katalógus rutincímei; ekkor még nem fut rutin vagy teljes elemzés |
| Kijelölt rutinok előkészítése | `RoutineBatchViewModel.PrepareSelectedAsync` | `GetDefinitionAsync`, majd `RoutineOptimizationService.PrepareAsync` | `RoutineOptimizationPlan`: módosítások, tesztelhetőség, teljes új definíció |
| Tesztadatjavaslat | `RoutineBatchViewModel.SuggestItemAsync` | `RoutineOptimizationService.SuggestTestCasesAsync` | Legfeljebb egy teljes teszteset vagy a hiányzó értékek indoka |
| Rutin-SELECT-ek tesztelése | `RoutineBatchViewModel.TestOneAsync` | `RoutineOptimizationService.TestAsync` | Esetenként és SELECT-enként összegzett `RoutineTestReport` |
| Kijelölt, tesztelt rutin mentése | `RoutineBatchViewModel.SaveOneAsync` | `RoutineOptimizationService.ApplyAsync` | Ellenőrzött DDL végrehajtása és véglegesítése |

A tömeges műveletek sorban hívják az egyedi szolgáltatásokat. Nem egyetlen, minden rutinra kiterjedő tranzakció dolgozik: egy rutin sikeres mentése akkor is megmaradhat, ha egy későbbi rutin mentése meghiúsul.

## Kapcsolat és névfeloldás

A [PostgreSqlConnectionStringFactory.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PostgreSqlConnectionStringFactory.cs) `Create` metódusa állítja össze az Npgsql-kapcsolatot. A szolgáltatás a bemeneti kapcsolati beállításokat másolja, így az ablak későbbi szerkesztése nem módosítja a folyamatban lévő kérés célját. A jelszó külön paraméter, nem része a mentett kapcsolati profilnak. Az alap kapcsolódási és parancsidőkorlát 10 másodperc, a pooling kikapcsolt; a mérési szolgáltatás saját parancsidőkorlátot ad.

`OpenAsync` sikertelen nyitáskor is lezárja a kapcsolatobjektumot. A sikeresen megnyitott kapcsolat, tranzakció és olvasó jellemzően `await using` hatókörben él, ezért kivételnél is felszabadul.

A [PostgreSqlSessionSetup.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PostgreSqlSessionSetup.cs) két közös beállítást végez:

- `ConfigureReadOnlyAsync`: `SET TRANSACTION READ ONLY`, alapból 10 másodperces `statement_timeout`, 3 másodperces `lock_timeout`.
- `SetSearchPathAsync`: tranzakcióra helyi `pg_catalog, <idézett kijelölt séma>, pg_temp` keresési útvonal. A sémanév adatparaméterként és `quote_ident` használatával kerül a beállításba. A mérés és EXPLAIN a séma használati jogosultságát is megköveteli.

A beépített névtér első helye csökkenti a függvény- és operátornév-feloldás bizonytalanságát. A rutinmérés ezen felül külön vizsgálja a tényleges táblákat és a támogatott műveleteket. A normál SQL-mérés nem kapja meg automatikusan a rutinok szigorúbb ellenőrzéseit.

A [DatabaseServiceBoundary.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/DatabaseServiceBoundary.cs) az Npgsql-hibából `DatabaseOperationException`-t készít. A felhasználó által kért megszakítás továbbterjed; az időtúllépést, zárolási hibát és egyéb adatbázishibát SQLSTATE vagy belső kivétel alapján különbözteti meg. A nyers adatbázishiba szövege helyett rövid, értelmezhető üzenet kerül a felületre.

## Egy SELECT terve és megfigyelései

A [ExecutionPlanAnalysisService.FetchActualAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/ExecutionPlanAnalysisService.cs) folyamata:

1. `ExplainQueryValidator.Validate`: pontosan egy SELECT legyen, SELECT INTO, sorzárolás és módosító CTE nélkül.
2. `AnalysisWorkflowService.AnalyzeSqlAsync`: parser és statikus SQL-szabályok. Ez CPU-munka, háttérszálon történik.
3. `PostgreSqlExplainService.GetActualPlanAsync`: kapcsolat, csak olvasható tranzakció, séma beállítása, majd `EXPLAIN (ANALYZE, BUFFERS, VERBOSE, SETTINGS, FORMAT JSON)`.
4. `PostgreSqlPlanService.ParsePlans`: a JSON-ból előbb DTO, utána belső `ExecutionPlan` és `PlanNode` fa készül. A mapper megőrzi a kiegészítő JSON-mezőket, például a `Filter`, `Sort Method` vagy `Shared Hit Blocks` adatot.
5. `AnalysisWorkflowService.AnalyzePlansAsync`, majd `Combine`: tervszabályok és az SQL–terv közös megfigyelései.
6. `EnrichAsync`: a terv és SQL érintett tábláihoz katalógusadatokat kapcsol. E rész hibája nem törli a már elkészült SQL- és tervmegfigyeléseket.
7. A ViewModel az eredményt a munkaterületre publikálja; a nézet adatkötései jelenítik meg a szöveget és a tervfát.

Az estimated ág `EXPLAIN (VERBOSE, FORMAT JSON)`-t használ, `ANALYZE` nélkül. Az actual ág végrehajtja a SELECT-et. Az időérték a PostgreSQL által jelentett `Execution Time`, nem a teljes hálózati vagy felületi várakozás ideje.

A [PostgreSqlQueryParser.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/Parsers/PostgreSqlQueryParser.cs) a NUL-t és hibás Unicode-ot is elutasítja. A SQL AST forráspozíciói UTF-8 bájtok; a .NET-karakterpozícióra váltás külön mapper feladata. Ez ékezetes szövegnél lényeges, ezért a pozíciók nem cserélhetők fel egyszerű egész számként. A `SqlStatementSummary.TextStart/TextLength` már .NET-karakterpozíció, a collectorok `SourceOffset` mezője viszont jellemzően a parser eredeti UTF-8 `Location` értéke.

## Metaadat: mire használjuk, és mire nem?

A [MetadataRewritePreparationService.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/MetadataRewritePreparationService.cs) először kikeresi a valódi táblahivatkozásokat. A [SqlTableReferences.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/SqlTableReferences.cs) megkülönbözteti a CTE-neveket a táblanevektől, és figyelembe veszi a CTE-k láthatósági sorrendjét.

`MetadataSnapshotLoader.LoadAsync` a PostgreSQL-megvalósításnál `PostgreSqlIndexMetadataService.LoadSnapshotAsync`-ra delegál. Ez legfeljebb 64 különböző tábla adatait olvassa egy csak olvasható `RepeatableRead` tranzakcióban. A `CatalogSql` C#-nyerssztringben található; nem külön SQL-fájl. A lekérdezés oszlopokat, típusokat, nullázhatóságot, kulcsokat, indexeket, statisztikákat és táblatulajdonságokat ad vissza JSON-ként. A környezeti beállítások és telepített bővítmények külön lekérdezésből kerülnek mellé.

A táblánkénti savepoint miatt egy jogosultsági vagy adatfeldolgozási hiba nem veszíti el az összes többi tábla adatát. Az `AnalysisMetadataSnapshotReader` ugyanazon fizikai táblára feloldott hivatkozásokat összerendezi, és új adatbáziskérés nélkül szolgálja ki a szabályokat. Másik kapcsolat/séma mellett nem használható fel.

A metaadat két külön helyen számít:

- Az átíró szabály csak igazolt kulcs-, típus- és NULL-feltétel mellett készít olyan javaslatot, amely ezektől függ. `RelationalRewritePreflight.CheckAsync` végrehajtás előtt friss adatokból újragenerálja ezt a javaslatot.
- `IndexMetadataAnalysisService`, `MetadataContextEvaluator`, `SqlFindingMetadataEvaluator` és `TrigramIndexAnalysis` a magyarázatokat gazdagítja. Egy szerkezetileg illeszkedő index nem jelenti azt, hogy a PostgreSQL használni fogja. A tervben megnevezett index sem feltétlenül futott le, például egy el nem ért ágban.

Rutinban a séma nélkül megnevezett tábla a későbbi hívó környezetében mást jelenthet. Ezért az ilyen rutin-SELECT-hez a program nem rögzít kulcsokra épülő átírást a jelenlegi séma alapján.

## Pontosan hogyan történik a két SQL összehasonlítása?

A [SqlRewriteComparisonService.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/SqlRewriteComparisonService.cs) először ellenőrzi a terv eredetét, a kapcsolati adatokat, az eredeti SQL-t és az átírási láncot. A kombinált javaslat minden lépésének az előző lépés kimenetéből kell indulnia. Az ismeretlen, kézzel módosított vagy már nem igazolható javaslat itt megáll.

A tényleges mérő a [PostgreSqlRewriteExecutionService.RunMeasuredAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PostgreSqlRewriteExecutionService.cs). Sorrendje:

1. **Normalizálás.** Mindkét SQL-t újraparszolja és egyetlen utasításként írja ki. Így a hozzáfűzött komment vagy második utasítás nem ronthatja el a köré épített SQL-t.
2. **Közös pillanatkép.** Egy kapcsolaton, `RepeatableRead`, csak olvasható tranzakcióban fut mindkét változat. A pár közben más tranzakciók adatváltozásai nem teremtenek két eltérő látható adatállapotot.
3. **Oszlopellenőrzés.** `ReadColumnsAsync`: `SELECT * FROM (<SQL>) AS result_columns LIMIT 0`. A két oszloplista neve és típus-OID-ja egyezzen. Ez a kimeneti szerződést ellenőrzi, még az értékek összevetése előtt.
4. **Sorok összevetése.** `CheckResultsAsync` két `MATERIALIZED` CTE-be helyezi a változatokat. Mindkét irányban `EXCEPT ALL` keresi az eltérést, és a két elemszámot is lekéri.
5. **Bemelegítés.** Egy-egy `EXPLAIN ANALYZE` mindkét oldalon. Ezek ideje nem része a benchmarknak.
6. **Öt mérési pár.** Páratlan körben az eredeti, páros körben a javasolt változat indul előbb. A `BenchmarkSample` megőrzi a sorrendet és a két időt.
7. **Összegzés.** `QueryBenchmark` mediánt számol. A két oldal megjelenített terv-JSON-ja a saját mediánjához legközelebbi, valóban lefutott körből származik. Ez nem feltétlenül ugyanaz a kör a két oldalon.
8. **ROLLBACK.** A szolgáltatás visszaadja a `RewriteExecutionReport`-ot a soreredménnyel, mintákkal, két JSON-nal és időbélyeggel.

Az összehasonlító SQL **a `CheckResultsAsync` metódusban van felépítve**, nem külön fájlban. Logikai alakja:

```sql
WITH original_rows AS MATERIALIZED (<eredeti SELECT>),
     suggested_rows AS MATERIALIZED (<javasolt SELECT>)
SELECT (SELECT count(*) FROM original_rows),
       (SELECT count(*) FROM suggested_rows),
       EXISTS (SELECT * FROM original_rows EXCEPT ALL SELECT * FROM suggested_rows)
       OR EXISTS (SELECT * FROM suggested_rows EXCEPT ALL SELECT * FROM original_rows);
```

A valódi CTE-nevek egyediek. Az `ALL` miatt az ismétlődő sorok darabszáma is számít. A NULL-okat a halmazművelet kezeli. **A sorrend nem része ennek a vizsgálatnak.** A már az egyes lekérdezésen belül érvényesített LIMIT hatása viszont benne van az összevetett eredményben. Azonos, de üres eredmény nem bizonyít hasznos gyorsulást; rutinmentéshez minden módosított SELECT-hez találatot adó, sikeres teszt is kell.

Ha nincs a típushoz megfelelő összehasonlító operátor, kollációs/típushiba van, vagy a szerver megszakítja az ellenőrzést, a savepointig visszagörgetve `Inconclusive` eredmény születhet. Rutinmérésnél a nem igazolt egyezés megállítja a futásidőmérést. Normál SQL-összehasonlításnál lehet mért idő akkor is, ha az eredményazonosság nem igazolható; ezt a két állapotot külön kell értelmezni.

### Időkorlátok és megszakítás

A forrás: [RewriteMeasurementLimits.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/RewriteMeasurementLimits.cs).

| Szakasz | Szerveroldali keret | Kliensparancs kerete |
| --- | --- | --- |
| Előkészítés, oszloppróba | 10 s | 15 s |
| Teljes soreredmény-ellenőrzés | 120 s | 125 s |
| Egy bemelegítő vagy mérési SELECT | 60 s | 65 s |
| Várakozás táblazárra a mérési tranzakcióban | 3 s | Az adott parancs kerete is érvényes |

Öt párnál az alapszolgáltatás teljes kerete `60 + 2×15 + 125 + 12×65 = 995` másodperc. A gyorsoptimalizálási szolgáltatás erre még két percet ad a környező lépésekhez. Ezek felső korlátok; egy lassú SELECT már a saját 60 másodperces kereténél megállhat. A hívó ViewModel saját műveletmegszakítása is hamarabb leállíthatja a folyamatot.

A `CancellationToken` a felülettől a szolgáltatásokon át az Npgsql-hívásokig jut. Külön token figyeli a teljes időkeretet. A diagnosztikai `Phase` megmutatja, hogy kapcsolódás, eredményellenőrzés, bemelegítés vagy melyik mérési kör alatt történt a hiba. Debuggerben hosszú ideig megállítva az alkalmazást időtúllépést is előidézhetsz; ez nem feltétlenül az eredeti hiba.

## Rutinból önálló SELECT, majd teljes új definíció

A [RoutineOptimizationPlanner.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/RoutineOptimizationPlanner.cs) az előkészítés központja. A `Prepare` az `Extract` és `Rewrite` két lépéséből áll. A gyorsítótár csak azonos forrásobjektum szintaktikai feldolgozását tartja meg, nem a metaadatok frissességét vagy a mentés engedélyét.

`ExtractCore` egyetlen CREATE FUNCTION/PROCEDURE fejlécet vár, ellenőrzi a rutin azonosságát és a paramétereket. Az OUT/TABLE mezők nem bemeneti paraméterek. A támogatott nyelvek SQL és PL/pgSQL; nem támogatott rutinjellemzőknél a terv indoklást kap.

- **SQL-törzs:** `SqlStatementRanges.Read` adja az utasítások karaktertartományait. A SELECT-eket külön vizsgálja; a cserék a törzsben hátulról haladnak, így a korábbi pozíciók nem tolódnak el.
- **PL/pgSQL-törzs:** [PlpgsqlRoutineDocument.Parse](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PlpgsqlRoutineDocument.cs) a natív PL/pgSQL-fából gyűjti a RETURN QUERY, SELECT INTO, FOR, PERFORM és támogatott beágyazott SELECT jelölteket. A dinamikusan összeállított SQL nem válik automatikusan statikus lekérdezéssé.
- **Forráshely:** [PlpgsqlSourceText.Locate](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PlpgsqlSourceText.cs) tokenhatár, környezet, sorinformáció és szöveg alapján illeszt. Külön kezeli, hogy a natív parser PERFORM-ot SELECT-ként adhat vissza, illetve az INTO-részt eltávolíthatja. Az illesztés nem egyszerű `IndexOf`, mert ismétlődő SQL-szöveg is lehet a törzsben.
- **Paraméter:** [PlpgsqlSelectFragment.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PlpgsqlSelectFragment.cs) elkülönített szimbolikus ParamRef-eket használ. Az eredeti AST-hivatkozásokat megőrzi, a bemeneteket index szerint köti, és a deklarált típust is az SQL-hez adja.
- **Átírás:** `RoutineOptimizationPlanner.Rewrite` a szimbolikus SQL-re ugyanazt az SQL-átíró szolgáltatást hívja. A tesztelhetőségi akadályok nem vesznek el attól, hogy szintaktikai javaslat készült.
- **Visszaillesztés:** `RestoreBindings` visszaállítja a paraméterek neveit; `ReplacementText` a PERFORM/INTO alakot. `BuildRestoredReplacement` csak az igazolt tartományokat cseréli, ellenőrzi a dollar-határolót, és a teljes új PL/pgSQL-definíciót újraparszolja.

A tesztértékek **csak a méréshez előállított SELECT-be** kerülnek. A mentett rutinban a paraméterek neve és működése marad meg.

`RoutineSelectContext` azt vizsgálja, használhat-e a SELECT korábban módosított bemenetet, helyi állapotot vagy korábban írt táblát. `RoutineSelectPreparation` a paramétertípusokat, literálokat és névütközéseket kezeli. `RoutineSelectSafetyGuard` a támogatott beépített műveleteken túl az adatbázisban ténylegesen feloldott táblákat is ellenőrzi: például RLS, öröklés, saját típus, egyedi operátor vagy függvény miatti bizonytalanság esetén nem tekinti automatikusan önállóan tesztelhetőnek a SELECT-et.

## Honnan jön a tesztparaméter?

A [RoutineParameterSuggestionService.SuggestAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/RoutineParameterSuggestionService.cs) sorrendben a megadott értékekből, literál alapértékekből és adatbázismintákból dolgozik. Az ismert LIMIT-paraméterhez 10-es próbakeretet is használhat. A [RoutineSampleQueryBuilder.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/RoutineSampleQueryBuilder.cs) a feltétel AST-jéből keresi meg, mely oszlophoz hasonlítjuk az adott paramétert.

Például `orders.notes LIKE '%' || p_note_fragment || '%'` esetén a támogatott mintafelismerés az érintett `notes` oszlopból vehet értéket. A mintában található `%`, `_` és `\` escape-et kap, hogy tényleges szövegként viselkedjen. Ez nem tetszőleges paraméternévhez adott kitalált szöveg.

A mintalekérdezés egy közvetlen táblából legfeljebb három sort olvas; csak a helyben értelmezhető szűréseket tartja meg. Együtt mintázott paraméterek értékeit együtt próbálja ki, hogy például az adott sor státusza és dátuma ne különböző mintasorokból kerüljön a jelöltbe. A teljes kombinálás korlátozott: legfeljebb 12 forrás és 288 jelölt, 30 másodperces teljes keresés, mintánként 2 másodperces SQL- és 1 másodperces zárkeret.

A mintavétel csak olvasható `RepeatableRead` tranzakcióban, mintánkénti savepointtal történik. Az első teljes, típushelyes jelölt lesz a javaslat. Ez **nem futtatja a teljes eredeti SELECT-et**, ezért nem garantál találatot minden JOIN, HAVING vagy más táblára vonatkozó feltétel mellett. Az eredményes tesztet a következő lépés igazolja.

## Mikor menthető a rutin?

A [RoutineOptimizationService.TestAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/RoutineOptimizationService.cs) minden teszteset összes értékét validálja a mérés előtt. A rutin definícióját a teszt előtt és a menthető jelentés rögzítésekor is újraolvassa. A részletes `RoutineCaseTestReport` tartalmazza a teszteset/SELECT sorszámot, a soreredményt, a benchmarkot vagy a hibát.

A sikeres jelentést a szolgáltatás saját `ConditionalWeakTable` nyilvántartása a konkrét eredeti/új definícióhoz, kapcsolathoz és tesztkéréshez köti. Másolt, módosított vagy korábbi mentésből visszaolvasott jelentés önmagában nem enged mentést. Az `ApplyAsync` újragenerálja a tervet, újraellenőrzi a definíciót és az átírás feltételeit, majd a nyilvántartott engedélyt a mentési kísérlet előtt eltávolítja.

A [PostgreSqlRoutineUpdateService.ApplyAsync](../../SqlPlanVisualizer/SqlPlanVisualizer.Infrastructure/PostgreSql/PostgreSqlRoutineUpdateService.cs) a tényleges író művelet:

1. Friss metaadattal vagy `ValidateUpdate` segítségével ismét igazolja az új definíciót.
2. `Serializable` tranzakciót indít. A DDL parancskeret 10, a zárkeret 5 másodperc, `check_function_bodies=on`.
3. Rutin-OID-hoz kötött tranzakciós advisory lock sorosítja az alkalmazás mentéseit. Külső adatbáziseszköz nem köteles ezt a lockot használni.
4. `ReadDefinitionAsync` pg_catalog névfeloldással visszaolvassa az aktuális definíciót, és az eredeti szöveghez hasonlítja.
5. Visszaállítja a kijelölt séma keresési útvonalát, és végrehajtja a teljes `CREATE OR REPLACE` definíciót.
6. Újraolvasás és `RoutineOptimizationPlanner.DefinitionsMatch`: a parserrel normalizált teljes definíció egyezzen, ne csak a javított SELECT.
7. Utolsó megszakítás-ellenőrzés után COMMIT. A már megkezdett COMMIT nem a felhasználói tokennel fut, mert egy megszakítás ilyenkor nem bizonyítaná a visszagörgetést.
8. Hiba esetén külön, 5 másodperces tokennel próbál ROLLBACK-et. A takarítás nem fedheti el az eredeti hibát.

Ha a COMMIT visszaigazolása kapcsolatprobléma miatt nem érkezik meg, `RoutineCommitUncertainException` keletkezik. Ilyenkor újra kell olvasni a rutint; a kód nem állíthatja biztosan, hogy a szerver nem mentette el.

## Debugger: végigjárható útvonalak

Kezdéshez Debug konfigurációban indítsd a Desktop projektet, kis tesztadatbázissal. A táblázat Watch változói az adott metódusban érvényes helyi nevek; a soron való túllépés után válnak elérhetővé. `F11` belép, `F10` átlép, `Shift+F11` kilép, `F5` a következő töréspontig fut. Aszinkron adatbázisműveletet ne értékeltess ki újra a Watch ablakban; az értékeket nézd, ne hívj mentő vagy mérő metódust.

### 1. SQL-elemzéstől a benchmarkig

Próbabemenet: `SELECT n FROM generate_series(1, 5) AS t(n) WHERE n IN (2);`. Az egyelemű IN átírásához nem kell saját tábla. Válassz érvényes kapcsolatot és használható sémát, indítsd az optimalizálást, majd a mérést.

| Megállás | Mit nézz? | Mire számíts? |
| --- | --- | --- |
| `QuickOptimizationMeasurementService.MeasureAsync` | `suggestion.OriginalSql`, `suggestion.SuggestedSql`, `measurementPairs` | Ugyanahhoz az eredeti SELECT-hez készült javaslat, 5 pár |
| `SqlRewriteComparisonService.ValidateSource` | `original.Pair.Plan.Origin`, `options` | Az SQL, séma és kapcsolat egyezzen |
| `PostgreSqlRewriteExecutionService.Normalize` | `parsed`, `result.Value` | Egyetlen SELECT, nem szöveges összefűzésből elfogadott több parancs |
| `CheckResultsAsync` | `original`, `suggested`, oszloplisták, `command.CommandText` | Ugyanaz a kimeneti név/típus; kétirányú EXCEPT ALL |
| `RunMeasuredAsync`, a check után | `check.Status`, `check.OriginalRows`, `check.SuggestedRows` | Egyező, nem üres eredmény; a mintánál egy sor |
| `ReadPlanAsync` | `sql`, visszatérő JSON és idő | Kétszer bemelegítés, utána tízszer mért kör |
| `RunMeasuredAsync`, a ciklus végén | `samples`, `benchmark`, `beforeJson`, `afterJson` | 5 pár, váltott kezdőoldal, mediánhoz választott tényleges tervek |

A teljes mérési jelentésben a `ResultCheck` és `Benchmark` külön adat, ezért egy időmérés önmagában nem egyezési bizonyíték.

### 2. Rutin kiemelése és visszaillesztése

Válassz kis, SQL vagy PL/pgSQL nyelvű rutint, amelyben szerepel egy egyszerűen átírható feltétel, például `WHERE t.status IN ('paid')`. Az egész rutint nem kell elindítanod a lépések követéséhez.

| Töréspont | Figyelt adatok | Ellenőrzés |
| --- | --- | --- |
| `RoutineBatchViewModel.PrepareSelectedAsync` | `candidate.Routine`, `definition` | Valóban a kijelölt rutint olvassa |
| `RoutineOptimizationPlanner.ExtractCore` | `source`, `parameters`, nyelv és törzs | Bemeneti paraméterek és fejlécazonosság |
| `PlpgsqlRoutineDocument.Parse` | `body`, jelöltek és fragmentumok | RETURN QUERY/INTO/PERFORM környezet felismerése |
| `PlpgsqlSourceText.Locate` | `candidate`, `occupied`, visszaadott tartomány | Ugyanaz a forrásrész, átfedés nélkül; ékezetes szövegnél is |
| `PlpgsqlSelectFragment.PrepareWithParameters` | `RewriteSql`, `bindings` | Rutinparaméter → szimbolikus paraméter → típus |
| `RoutineOptimizationPlanner.Rewrite` | `suggestion`, `changes`, blokk indoka | A javaslat és a tesztelhetőség két külön eredmény |
| `PlpgsqlRoutineDocument.BuildRestoredReplacement` | `restoredSelects`, új törzs | A paraméternevek visszaálltak; a rutin többi része megmaradt |

Az előnézet formázását külön vizsgáld: `RoutineDefinitionHighlight.Create` → `SqlDisplayFormatter.FormatRoutineDisplay`. A megjelenített sortörés nem a mentési igazolás; a kiemelés teljes megváltozott SELECT-tartományokat jelöl.

### 3. Tesztparaméter és rutinmérés

Töréspontok: `RoutineParameterSuggestionService.ReadSeeds` → `RoutineSampleQueryBuilder.FindSources` → `BuildSource` → `RoutineParameterSuggestionService.Candidates` → `BuildSuggestions`. Watch: a kézi `currentArguments`, a `seeds`, a mintalekérdezés SQL-je, a paraméterindexek és a kész értéklista. Részszöveges paraméternél lépj be a `TryPatternParameter` és `EscapeLikeSample` metódusba.

Ezután `RoutineOptimizationService.TestAsync` → `RoutineSelectPreparation.ReadValues` → `Bind` → `MeasureSelectAsync` → `PostgreSqlRewriteExecutionService.RunMeasuredAsync`. Hasonlítsd össze a **szimbolikus SQL-t**, a **konkrét tesztértékekkel mért SQL-t** és a **mentésre szánt teljes definíciót**. Csak a középső tartalmazhatja a teszthez behelyettesített literálokat.

Ha egy SELECT kimarad, nézd a `RoutineSqlChange.CanTest` értékét és az indokot; ha az eredmény üres, a `RoutineCaseTestReport` soreredményét és a teljes `RoutineTestReport.CanApply` értéket. Paraméter nélküli rutinnál új paraméterjavaslat nem tudja megváltoztatni az üres eredményt.

### 4. Mentés és hibaágak

A mentés tesztadatbázist módosít; előtte nézd át az előnézetet. Töréspontok: `RoutineOptimizationService.ApplyAsync` → `ValidatePlanAsync` → `EnsureCurrentDefinitionAsync` → `PostgreSqlRoutineUpdateService.ApplyAsync` → `RoutineOptimizationPlanner.DefinitionsMatch`. Watch: a `report.CanApply`, az eredeti és új definíció, a `current` és `updated` katalógusszöveg. A `CommitAsync` előtt az adatbázison kívül még nem látható véglegesített változás.

Külön érdemes kipróbálni:

- Hibás SQL-szintaxis: a parsernél álljon meg, adatbázisparancs előtt.
- Paraméterként függvényhívás vagy hiányzó érték: `ReadValues` utasítsa el a nem literál bemenetet.
- Rutin kézi módosítása előkészítés és mentés között: az aktuális definíció ellenőrzése állítsa meg a mentést.
- Megszakítás mérés közben: `OperationCanceledException`, lezárt erőforrások, nincs menthető félkész jelentés.
- Eredményegyezés, de nulla sor: a felület ne állítson hasznos gyorsulást és ne engedje ebből önmagában a rutin mentését.
- Mérés alatti timeout: `DiagnosticLog.Write` hívásnál nézd a `DiagnosticContext.Phase` és `Round` értéket. A napló helyét a [tárolási útmutató](tarolas-es-export.md) részletezi.

Automatizált, célzott debughoz jó belépők a [RewriteExecutionTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RewriteExecutionTests.cs), [RoutineOptimizationPipelineTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RoutineOptimizationPipelineTests.cs), [RoutineParameterSuggestionTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RoutineParameterSuggestionTests.cs), [RoutineSelectSafetyTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RoutineSelectSafetyTests.cs) és [RoutineCatalogUpdateTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RoutineCatalogUpdateTests.cs). A teszt nevén jobb kattintás → **Debug Test**: ekkor a fenti szolgáltatás-töréspontok felületi kattintás nélkül is elérhetők; az adott teszt setupja mutatja, melyik függőség tesztpéldány és melyik valódi adatbázis.
