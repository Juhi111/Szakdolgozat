# Kódáttekintés – 2026. december 10.

Az áttekintés a Core, Infrastructure és Desktop rétegekre, valamint a hozzájuk tartozó tesztekre és belépési pontokra terjedt ki. A cél a párhuzamos folyamatok csökkentése, az elérhetetlen kód eltávolítása és a meglévő működés hibáinak javítása volt.

## Elvégzett változtatások

| Terület | Talált probléma | Változtatás |
| --- | --- | --- |
| Régi WPF-felület | A MainWindow és az abból nyíló összegző/javaslatablakok már nem voltak elérhetők a tényleges induló felületről. | A régi ablaklánc eltávolítva. Az aktív terv-, kvíz- és tudástárvezérlők megmaradtak, tesztjeik az aktuális felületet használják. |
| Szolgáltatások összeállítása | A gyors felület a régi főablak függőségeit is létrehozta, és két tervelemző szolgáltatást példányosított. | Közös AnalysisServices példánycsoport közvetlen létrehozása. |
| Rutinkeresés | A kereső és a tömeges lista megismételte az előkészítő ciklust; az utóbbi a felületi szálon dolgozott. | Közös, megszakítható háttérfeldolgozás és egységes találati/kimaradási szabály. |
| Régi rutinoptimalizáló | A RoutineRewritePlan és a korábbi paraméterező útvonal csak régi tesztekből volt használva. | A kerülőút törölve; a tesztek a jelenlegi planner/binder és mérési szolgáltatásokra átvezetve. |
| Rutinok mérhetősége | Egy nem használt, de nem támogatott típusú paraméter mellett a rutin mérhetőnek tűnhetett, majd a mérés rögtön elutasította. | A típuskorlátot már előkészítéskor jelezzük. |
| Rutin definíciójának lekérése | A kereső és a mentő szolgáltatás ugyanazt az azonosítóellenőrző SQL-t tartalmazta. | Közös lekérdezés; a mentés saját tranzakciója megmaradt. |
| Állapotüzenetek | Több hosszú művelet másként védte a végleges visszajelzést a késői progress üzenetektől. | Közös OperationProgress élettartamkezelés az SQL-mérésben és a rutinok mérési/javaslási folyamatában. |
| Fájlmentés | Hat mentési hely külön ismételte az ideiglenes fájl létrehozását, cseréjét és takarítását. | Közös AtomicFileWriter, a különböző felülírási és mappakezelési szabályok megőrzésével. |
| SQL AST | Sikertelen átírási próbákhoz is teljes AST-másolat és scope-bejárás készült. | A teljes fa másolása csak találatkor történik; a próbafeltételek továbbra is elszigetelt másolatok. |
| Null-ellenőrzések | Négy ThrowIfNull a nameof eredményét ellenőrizte az átadott objektum helyett. | A tényleges argumentum ellenőrzése, regressziós tesztekkel. |
| Tervmagyarázat | Azonos nevű, eltérő sémájú vagy aliasú táblák olvasásai összekeveredhettek. | A magyarázatcsoportok teljes táblaazonosságot használnak. |
| Tervkártyák | Egy tulajdonságon belül ismételten felépültek és bejáródtak ugyanazok a csoportok. | A már elkészült kártyák és csoportok újrafelhasználása. |
| Tervgráf | Az állapottároló minden korábbi tervet erős referenciával tartott meg. | Gyenge kulcsú állapottárolás; ürítéskor kijelöléstörlés, élő tervhez visszatéréskor állapot-visszaállítás. |
| Előzménycímke | A rutinból megnyitott mérés általános SQL-összehasonlításként jelent meg. | A rutin SELECT-mérésének megfelelő címke. |
| Dokumentáció | A README régi felületeket és nem létező dokumentumhivatkozásokat is tartalmazott. | Az aktuális folyamatok, indítás, korlátok és tesztelés egy helyen. |

## Szándékosan külön maradt

- Az SQL-megfigyelések, átírási szabályok és végrehajtási feltételvizsgálatok eltérő feladatokat végeznek. A futás előtti metaadat-ellenőrzés és a generált SQL újraparszolása védelmi lépés.
- A normál EXPLAIN, az ismételt mérés és a szigorú rutinos SELECT-mérés tranzakciós és ellenőrzési feltételei nem azonosak.
- A rövid alapfogalmak/átírási magyarázatok és a részletes tudástár összekapcsolt nézetek; nem két versengő optimalizáló folyamat.
- A fájlspecifikus adat-előállítás, felülírási engedély és mappalétrehozás a hívóknál maradt. Csak az írás közös mechanizmusa került egy helyre.

## A szabályok következő javítási köre

- A relációs átírások a katalógusban ténylegesen feloldott, séma nélküli SQL-táblanevekkel is működnek. A javaslat rögzíti a sémát, a futás előtti ellenőrzés újra feloldja az eredeti neveket. Bizonytalan kötés és CTE-névütközés esetén kimarad az átírás.
- Az aktív SQL- és rutinelőkészítés közös metaadat-szolgáltatást használ. Az egyedi és tömeges rutinút is ugyanazt az aszinkron előkészítést hívja. Rutinban a hívófüggő, séma nélküli táblanevekre nem alapozunk új kulcsfüggő átírást.
- A dátumcast és a `date_trunc` a támogatott környezetben típus nélküli ISO literált is kezel. A DISTINCT → ROW_NUMBER alternatíva az EXTRACT kimenetére explicit aliast kér a verziófüggő oszlopnév helyett.
- A Cartesian-felismerés az egyszerű WHERE és AND/OR feltételágak kapcsolatait is vizsgálja. A különálló táblacsoportokat megnevezi; az összetett, bizonytalan alakokat továbbra is kihagyja.
- A konkrét SQL-találathoz hozzárendelhető a kifejezésindex, az érintett NOT IN oszlop nullázhatósága és a DISTINCT kimenetébe eső teljes kulcs. A megosztott találatok változatlanok, a bizonyíték az adott elemzés pillanatképéhez tartozik, és az előzményben is megmarad. A normál mérés eredményéhez a ténylegesen mért eredeti terv alapján kérjük le ezt a kiegészítést.
- Külön indítható [értékelési összeállítás](docs/evaluation/README.md) készült hét szabályhoz. A nyers párokat, terveket és a lassabb vagy változatlan eredményeket is megtartja; nem állít általános pontosságot a kis, kézzel kiválasztott korpuszból.

## Később mérlegelhető

1. A szabályonként megismételt SQL-parszolás további csökkentése. Ehhez az ISqlRewriteRule szerződését és az AST módosíthatóságát együtt kell áttervezni; a mostani változás csak a felesleges teljes másolatokat hagyja el.
2. A sémaellenőrző és search_path-beállító SQL további közösítése. A tranzakciós különbségeket közben meg kell őrizni.
3. A részben mérhető rutinok külön megjelölése. Jelenleg legalább egy önállóan mérhető SELECT elegendő a vizsgálathoz, de a teljes módosítás mentéséhez minden módosított SELECT sikeres ellenőrzése szükséges.

## Ellenőrzés

A változtatásokhoz regressziók készültek többek között a megszakításra és késői visszajelzésekre, a mentési hibákra, az AST-módosítások elszigetelésére, a különböző rutinlisták azonosságára, az aktuális rutinmérési/mentési útvonalra és a tervgráf memóriafelszabadítására.

A törölt ablakokhoz kötött tesztek közül a még használt vezérlők vizsgálata átkerült az aktív felületre. A megszűnt, elérhetetlen felület működését ellenőrző tesztek is megszűntek; a tesztek darabszáma ezért önmagában nem összehasonlítható a korábbi állapottal.

Az automatikus ellenőrzés Core/PostgreSQL-, platformfüggetlen ViewModel- és Windows WPF-futtatásból áll; a futási bizonyítékokat a branch GitHub Actions eredményei tartalmazzák.

## Második karcsúsítási kör – 2026. december 15.

| Terület | Módosítás |
| --- | --- |
| Elavult belépési pont | A solutionon kívüli, .NET 10-es `ConnectionTest` konzolprojekt törölve; az aktív WPF kapcsolatpróba változatlan. |
| Előzmények | A nem hívott `AnalysisHistoryRecorder` és szerződése törölve. A tényleges előzménymentés és fájlolvasás megmaradt. |
| SQL AST | A fordított összehasonlítás operátorát hat hely egyetlen `RewriteAst.ReverseComparison` segéddel kezeli. |
| Adatbázis | Közös olvasási tranzakcióbeállítás és keresési útvonal; a hívók saját izolációja és jogosultsági ellenőrzése változatlan. |
| Határértékek | Közös mérési darabszám és validáció, egy táblaszámkorlát, névvel ellátott navigációs indexek, JIT/tervezési határértékek, átírási lépésszámkorlát. |
| WPF-tesztek | Közös STA-futtató és vizuális fa bejáró, a szinkron és aszinkron viselkedés külön megőrzésével. |
| CI | A Linux csomag egyszer, PostgreSQL-lel fut; a teljes ViewModel-csomag csak a Windows WPF futásban szerepel. A külön ViewModel projekt opcionális, nem része a normál solutionnak. A platformfüggő Unicode/PLpgSQL ellenőrzés megmaradt. |
| Tesztstátusz | Egy valódi PostgreSQL-integráció adatbázis nélkül nem látszik többé sikeresnek: ugyanazt a skip attribútumot használja, mint a többi integráció. |

A redundáns futtatások megszüntetése nem azonos a különböző SQL-szemantikai határesetek törlésével. A pozitív/negatív átírások, NULL, típushatárok, eredményazonosság, rutinmentési és WPF navigációs esetek külön ellenőrzése megmarad. Néhány teszt most először fut valódi adatbázissal a normál CI-ben, mert a korábbi névszűrő kizárhatta őket.

A felületből jelenleg nem elérhető önálló sémaátvizsgálót nem töröltük: ez az idegenkulcs-index szabály egyetlen nem tesztbeli hívója. Eltávolítása vagy bekötése külön funkcionális döntés. A szabályonkénti AST-parszolás csökkentése, a diagnosztikai modellek közösítése és a konfigurációs küszöbértékek további egységesítése későbbi, külön tesztelt átalakítást igényel. A numerikus SQL-literálokat, matematikai konstansokat és tesztadatokat nem váltottuk indokolatlan névkonstansokra.

## Harmadik karcsúsítási kör

- Az automatikus SQL-átírások keresése kihagyja a csak alternatívát előállító szabályokat; az alternatívák keresése pedig az automatikus szabályokat. A regisztrációs sorrend és a külső szabályok alapértelmezett működése megmarad.
- A mérési mediánokat és a tartományok átfedését egyszer számítjuk ki, nem minden felületi lekérdezésnél. A rövid és részletes szöveg azonos küszöbértékeket használ.
- Öt ismétlődő teszteset ellenőrzése átkerült a már létező rövid/részletes értékelési tesztekbe; a formázás és a véletlen eredmények figyelmeztetése külön maradt. Egy új regresszió védi az automatikus/alternatív szabályok szétválasztását.
- A teljes adatbázisos CI felszínre hozott egy tesztkonfigurációs hibát: a jogosultsági teszt ideiglenes felhasználója jelszó nélkül próbált SCRAM-hitelesítést. Az elszigetelt teszt véletlen jelszóval hozza létre ezt a felhasználót.

## Negyedik karcsúsítási kör

- Az egy gyárból létrehozott SQL-átíró szabályok az utoljára feldolgozott SQL bemeneti AST-jét közösen olvassák. A relációs szabályok a sémafeloldás előtt külön másolatot készítenek; az összes módosítás elkülönített jelöltet használ. Az új SQL új parszolást vált ki, a generált SQL szintaktikai ellenőrzése változatlan. A gyorsulás mértéke nincs benchmarkkal igazolva.
- A százalékos eltérés és a mérési tartományok egyértelműségének vizsgálata a QueryBenchmark feladata; a normál SQL és a rutin eredménynézet nem ismétli meg a számítást.
- A rutinmunkamenet verzió- és megszakításkezelésének közös kezdő- és zárólépése van; a mentés különleges véglegesítési sorrendje megmarad. A mentési időkorlát névvel ellátott konstans.
- Hat tesztosztály ugyanazt a rögzítő EXPLAIN tesztduplát használja, a késleltetett mérést szimuláló külön fake megmaradt. Az időértékelés és típusellenőrzés ismétlődő tesztjei összevonva; a domain, időzóna, NULL, érvénytelen idő és megszakítás esetek ellenőrzése megmarad.

## Ötödik karcsúsítási kör

- Az aktív felület által már nem használt két régi terv-összehasonlítót (PlanNodeComparison, PlanWorkComparison), modellpropertyjeiket és a kizárólag ezeket tesztelő eseteket eltávolítottuk. A működő tervnézet, műveletkártyák és tervváltozás-magyarázatok változatlanok.
- Két nem használt interfész és a már nem hívott külön, nem összevont SQL-javaslatkészítő belépési pont megszűnt. A Unicode utasításhatárok és a hibás tartomány tesztjei a ténylegesen használt összevont belépési pontot vizsgálják.
- A külön, solutionon és CI-n kívüli ViewModels.Tests projekt csak a Windows-tesztprojekt forrásait linkelte; megszűnt. A WPF projektben az összes érintett teszt megmaradt, az önálló Linux ViewModel-futtatási lehetőség viszont megszűnt.
- A kapcsolat opcióinak másolása egy helyen történik; öt tervfa-bejárás, kilenc SQL-azonosító-idéző megvalósítás és az adatbázisos search_path beállítások közösítve. Az EXPLAIN, mérés és mintavétel továbbra is sémalétezést és USAGE jogosultságot ellenőriz, immár közös lekérdezéssel. A többi hívó korábbi tranzakciós feltételei változatlanok.
- A mintavételi, mentési, visszagörgetési és vizualizációs határértékek beszédes neveket kaptak. A mentés advisory lock kulcsa változatlan; a sémaátvizsgáló és idegenkulcs-index szabály kódja megmaradt, mert később külön funkcionális döntés szükséges hozzájuk.
- A meglévő PostgreSQL jogosultsági teszt az EXPLAIN szolgáltatáson keresztül is ellenőrzi az engedélyezett, tiltott és hiányzó sémákat. A két régi terv-összehasonlítóhoz kötődő tesztek törlése nem érinti a használt tervvizualizáció regresszióit.

## Tesztkód-karcsúsítás

A teljes kiinduló tesztfájl-leltár és az egyes fájlok döntései: [docs/test-audit.md](docs/test-audit.md). A parser és a diagnosztikai szabályok átfedő eseteit összevontuk, a tervtárolási szabályok és a WPF tesztsegédek közös kódot használnak. Az adatbázisos biztonsági és eredményegyezési esetek, határértékek és felületi regressziók megmaradtak. Az alkalmazáskód ebben a körben változatlan.
