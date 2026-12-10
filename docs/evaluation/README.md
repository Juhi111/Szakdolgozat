# SQL-átírások reprodukálható értékelése

Ez az összeállítás hét szabályt vizsgál hét pozitív és hét negatív kontrollon. A tényleges átíró szabályokat, a futás előtti metaadat-ellenőrzést és az alkalmazás eredményellenőrző/mérő szolgáltatását használja. Az eredmény egyezését és az elvárt felismerést ellenőrzi; a gyorsulás nem tesztfeltétel.

A futtató a [RuleEvaluationTests.cs](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/RuleEvaluationTests.cs), a determinisztikus adatgenerátor a [setup.sql](../../SqlPlanVisualizer/SqlPlanVisualizer.Tests/TestData/Evaluation/setup.sql). Nem módosítja a termék felületét vagy az optimalizálási döntéseket.

## Futtatás

A futtató saját, véletlen nevű sémát hoz létre egy külön fejlesztői tesztadatbázisban, majd a futás végén törli. A séma 5000 ügyfelet, 50 000 rendelést és 50 001 nullázható kulcsú rendelést tartalmaz. Ezért a kapcsolat ne éles adatbázisra mutasson; az alkalmazás normál SELECT-mérésének nincs szüksége ilyen adatgenerálásra.

Mindkét környezeti változó szükséges. Nélkülük a teszt kimarad, nem ad látszólag sikeres, mérés nélküli jelentést. A példában a jelszót a saját elkülönített tesztadatbázisodhoz kell megadni.

```bash
export SQLPLAN_METADATA_TEST_CONNECTION='Host=localhost;Port=5432;Database=rewrite_tests;Username=postgres;Password=TESZTJELSZO;SSL Mode=Disable'
export SQLPLAN_RULE_EVALUATION_OUTPUT="$PWD/TestResults/RuleEvaluation"
export SQLPLAN_EVALUATION_REVISION="$(git rev-parse HEAD)"
dotnet test SqlPlanVisualizer/SqlPlanVisualizer.Tests/SqlPlanVisualizer.Tests.csproj \
  --filter FullyQualifiedName~RuleEvaluationTests --configuration Release
```

PowerShell alatt ugyanezek a változók `$env:SQLPLAN_METADATA_TEST_CONNECTION`, `$env:SQLPLAN_RULE_EVALUATION_OUTPUT` és `$env:SQLPLAN_EVALUATION_REVISION` alakban adhatók meg. Az alkalmazási kapcsolat a `SSL Mode=Disable` vagy `SSL Mode=VerifyFull` beállítást használja. A verzióazonosítóhoz helyi módosítások esetén hozzá kell írni, hogy a munkapéldány eltér a committól.

A jelentés négy fájlból áll:

| Fájl | Tartalom |
| --- | --- |
| `report.md` | Áttekintő táblázat, mérési környezet, eredeti és javasolt SQL, értékelés |
| `summary.csv` | Feldolgozható, ponttal írt milliszekundumos mediánok és ellenőrzési eredmények |
| `report.json` | Az öt mérési pár nyers időadatai, ellenőrzési eredmények és a ténylegesen mért reprezentatív tervek |
| `setup.sql` | A mérésben használt táblák, adatok és indexek reprodukálható létrehozása |

Az exportban a mérés véletlen sémanevét `spv_rule_evaluation` váltja fel az olvashatóság érdekében. A kapcsolat jelszava és kapcsolati karakterlánca nem kerül a jelentésbe. A sémanevet az exportált SQL-ekben és tervadatokban is egységesítjük.

A repóban található [példafuttatás jelentése](results/report.md), [CSV-összegzése](results/summary.csv) és [nyers eredményei](results/report.json) valódi PostgreSQL-mérésből származnak. A pontos verzió és a mérés időpontja a jelentésben szerepel; új futtatás eltérő időket adhat.

## A kontrollminták

Minden sorban csak a megnevezett szabály találatát értékeljük; ugyanahhoz az SQL-hez más szabály adhat jogos javaslatot. A negatív kontroll egy tudatosan nem támogatott vagy nem helyesen átírható alak, nem feltétlenül hibás SQL.

| Szabály | Pozitív kontroll | Negatív kontroll |
| --- | --- | --- |
| `DATE_CAST_RANGE_REWRITE` | Timestamp oszlop nap szerinti szűrése ISO dátummal | Kétértelmű, DateStyle-függő dátumszöveg |
| `DATE_TRUNC_RANGE_REWRITE` | Havi szűrés hónapkezdő időponttal | Nem hónapkezdő határérték |
| `HAVING_GROUP_KEY_REWRITE` | Csoportosító oszlop szűrése HAVING-ban | A COUNT eredményének szűrése |
| `NOT_IN_EXISTS_REWRITE` | Mindkét kulcs NOT NULL; a belső halmaz ismétlődő | A belső kulcs nullázható és NULL-t tartalmaz |
| `LEFT_JOIN_ANTI_REWRITE` | A jobb oldali, nem nullázható azonosító IS NULL vizsgálata | Nullázható, nem kapcsolási oszlop IS NULL vizsgálata |
| `REDUNDANT_DISTINCT_REWRITE` | A teljes elsődleges kulcs szerepel a kimenetben | Ismétlődő csoportkód, egyedi kulcs nélkül |
| `DISTINCT_ROW_NUMBER_REWRITE` | Ismétlődő csoportkódok DISTINCT-je | Változó értékű `random()` kimenet |

A ROW_NUMBER-változat külön választható alternatíva; a jelentés nem kezeli automatikusan előnyösebb megoldásként. A negatív kontrollokat akkor sem futtatjuk átírva, ha hibásan megjelenik hozzájuk egy javaslat: ez felismerési hibaként kerül a jelentésbe, és a teszt megbukik.

A rendelések ügyfélkulcsa és az ügyfelek csoportkódja ismétlődik. A `nullable_orders` egy NULL ügyfélkulcsot, az `orders` pedig 50 NULL összeget is tartalmaz; a napi dátumos pozitív kontroll eredményébe is kerül NULL összeg. A LEFT JOIN negatív kontrollja ezért találhat csatlakozó rendelést NULL összeggel: ez nem azonos a rendelés hiányával.

## Mérési módszer és értelmezés

Minden pozitív kontrollnál friss adatbázis-metaadat alapján ellenőrizzük a szabály feltételeit. A `Passed` a megvalósított ellenőrzések sikerét jelenti; az `Unknown` azt, hogy nincs minden előfeltételhez gépi bizonyítás. A jelentés ezt külön megőrzi. Az eredményellenőrzés a sorokat, értékeket, típusokat és ismétlődéseket vizsgálja; a sorrendet nem. Minden pozitív kontrollnak nem üres eredményt kell adnia.

A mérés szabályonként egy kapcsolaton, közös, csak olvasható REPEATABLE READ tranzakcióban történik. Az eredményellenőrzés után mindkét változat kap egy bemelegítő futást, majd öt mérési pár következik váltott sorrendben. A táblázat a mediánt mutatja. A tervek a saját mediánjukhoz legközelebbi, valóban lefutott minták; nem számított átlagtervek. A futtató tesztgyűjteménye nem fut más xUnit-tesztekkel párhuzamosan.

Az „azonos műveletfa” az operátorokat, a kapcsolás/aggregálás módját, a táblák és indexek nevét, a párhuzamos jelölést és az ágak szerkezetét hasonlítja össze. Nem hasonlítja össze a teljes terv valamennyi feltételét, becslését és költségét. Azonos műveletfa ezért nem bizonyít teljes tervazonosságot vagy azonos futásidőt.

Az összeállítás a felismerésről és a teljesítményről külön állítást tesz. A HAVING és anti JOIN átalakításait a PostgreSQL optimalizálója maga is elvégezheti, a materializált ROW_NUMBER-változat pedig többletmunkát okozhat. Az azonos vagy lassabb eredmény is megtartandó mérési eredmény.

Ez egy kisméretű, kézzel kiválasztott kontrollkészlet. A „7/7 felismert” vagy „0/7 nem várt találat” nem általános precision/recall, és nem igazolja az átírás helyességét minden lehetséges adaton. A szakdolgozat végső értékeléséhez külön, előre rögzített, bővebb tesztkorpusz, több adateloszlás és ismételt teljes futtatás szükséges. A PostgreSQL-verziót, szerverbeállításokat, terhelést és gyorsítótárhatást az eredmények mellett kell értelmezni; a kliens hardveradata önmagában nem a szerver hardverleírása.
