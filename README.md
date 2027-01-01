# SqlPlanVisualizer – PostgreSQL lekérdezéselemző

SZTE szakdolgozati projekt: C#/.NET 8 és WPF alkalmazás SQL-lekérdezések, PostgreSQL végrehajtási tervek és rutinok vizsgálatához.

## Indítás

Windows és .NET 8 SDK szükséges. Visual Studióban a .NET asztali fejlesztési komponens legyen telepítve.

```sh
dotnet run --project SqlPlanVisualizer/SqlPlanVisualizer.Desktop
```

A megoldás: `SqlPlanVisualizer/SqlPlanVisualizer.sln`. Az induló projekt a `SqlPlanVisualizer.Desktop`; az aktuális főfelület az `OptimizationPreviewWindow`.

## Fejlesztői útmutatók

A kód első olvasásához és a funkciók végigkövetéséhez:

- [A program működése a belépéstől az eredményig](docs/fejlesztoi/program-mukodese.md): rétegek, adatmodellek, osztályok közötti hívások és felületi eredmények.
- [Hibakeresési útmutató](docs/fejlesztoi/debug-utmutato.md): Visual Studio-lépések, kis tesztadat, funkciónkénti töréspontok, figyelt változók és elvárt állapotok.
- Részletes alrendszerek: [Desktop](docs/fejlesztoi/desktop-folyamatok.md), [SQL-szabályok](docs/fejlesztoi/sql-szabalyok.md), [adatbázis és rutinok](docs/fejlesztoi/adatbazis-es-rutinok.md), [tárolás és export](docs/fejlesztoi/tarolas-es-export.md).

A saját működési kód rövid magyar kommentjei a metódusok célját és a nem nyilvánvaló döntéseket magyarázzák. A generált és külső csomagból származó kódot nem módosítjuk.

## A felület használata

| Fül | Tartalom |
| --- | --- |
| SQL és rutin | SQL beillesztése vagy betöltése, függvények és eljárások keresése |
| Eredmények | Eredményegyezés és mért futásidők rövid összegzése |
| Tervek | Eredeti és javasolt terv, műveletmagyarázatok és változások |
| Javasolt SQL | Átírások, opcionális változatok, ellenőrzés és `.sql` letöltés |
| Részletek | Átírási magyarázatok és elemzési megállapítások |
| Tudástár | Adatbázis- és SQL-alapfogalmak, átírási szabályok, gyakori EXPLAIN-műveletek és megfigyelések témakörökbe rendezve |
| Gyakorlótér | Segített gyakorlás és önálló tudáspróba mintatervekkel |
| Rutinok | Egy vagy több rutin közös előkészítése, tesztesetei, mérése és külön mentése |

Az **Optimalizálás és összehasonlítás** elkészíti az SQL-javaslatokat, majd elvégzi az ellenőrzést és az ismételt mérést. A **Csak SQL-javaslatok** külön, futtatás nélkül használható. A **Terv lekérése** lefuttatja a SELECT-et, és a mért végrehajtási tervét nyitja meg. Új SQL betöltése törli a korábbi munkamenet mérési eredményeit; egy opcionális változat elkészítése az aktuális munkamenetben marad.

A **Javasolt SQL** fül minden kártyáján az **SQL letöltése (.sql)** az adott változat formázott SQL-jét menti UTF-8 fájlba. A mért javasolt terv JSON-ként is menthető. A **Mi változott?** listában minden átírástípus egyszer szerepel, az előfordulások számával. A mérési táblázat zölddel jelöli a gyorsabb javasolt futásokat, ha az eredményellenőrzés nem üres, egyező sorokat igazolt.

Az **Archív** menü az offline elemzést és a mentett előzményeket nyitja meg. Ha az offline tervhez SQL-fájlt is választasz és megerősíted a párosítást, a kiválasztott SELECT-re ugyanaz a szabálymotor készít SQL-javaslatokat, adatbázis-metaadatok lekérése nélkül. A kulcs- vagy NULL-adatot igénylő átírások kimaradnak; a többi javaslat feltételeit és magyarázatát a **Javasolt SQL** és a **Részletek** mutatja. Az eredményegyezés és a gyorsulás nincs ellenőrizve, a mérési gomb offline módban nem jelenik meg. A javaslat letölthető; a meglévő SQL-szerkesztő változatlan marad. Csak JSON betöltésekor továbbra is önálló tervelemzés készül. Az aktuális megfigyeléseket a **Részletek → Elemzési megállapítások** mutatja; a nézet megnyitása nem futtat új lekérdezést. A **Tanulás** menüből is elérhető a tudástár és a gyakorlótér. A **Beállítások** kezeli többek között az automatikus előzménymentést és a források mentését.

A **Tudástár** témakör és keresőszöveg szerint szűrhető. A cikkekben bővebb magyarázatok és példák találhatók; az optimalizálási felület rövid összefoglalói változatlanul tömörek maradnak. A **Gyakorlótér** egy feladatválasztót használ, a kijelölt tervművelet adatai közvetlenül a kérdés alatt láthatók. Gyakorláskor a válasz után rövid, zöld vagy piros keretes visszajelzés, egy magyarázat és tudástári link jelenik meg; a tudáspróba lezárásáig a helyességet nem áruljuk el. Másik fülre lépve a folyamatban lévő feladatsor és a válaszok megmaradnak.

## Egyedi és tömeges rutinoptimalizálás

A rutinok feldolgozása három külön indítható lépésből áll. Az egyedileg megnyitott rutin ugyanezt a felületet használja, közvetlenül a második lépésnél.

1. **Szűrés és kijelölés:** keress séma vagy névrészlet alapján, majd jelöld ki a vizsgálandó rutinokat. A keresés csak katalógusadatokat olvas, legfeljebb 200 találatot mutat; nem tölti le és nem elemzi végig az adatbázis összes definícióját. A **Kijelöltek előkészítése** kizárólag a kijelölt rutinok definícióját tölti be és készít hozzájuk átírást. Az át nem írható vagy nem mérhető rutinok kihagyási oka megmarad. Új keresés lecseréli a korábbi munkamenetet.
2. **Kijelöltek vizsgálata:** a gomb sorban feldolgozza az előkészített rutinokat. A hiányzó tesztparaméterekhez adatmintából kér javaslatot, a megadott értékeket megőrzi. Ezután minden megadott tesztesettel ellenőrzi és méri a módosított SELECT-eket. Ha az eredmények eltérnek, vagy az összehasonlítás nem dönthető el, az adott SELECT bemelegítése és ismételt mérése kimarad. A hiányos teszteset és egy rutin hibája nem állítja meg a többi rutin vizsgálatát. Egy rutin külön is újramérhető.
3. **Ellenőrzött módosítások mentése:** nézd át az eredménylistát, és hagyd kijelölve a menteni kívánt rutinokat. A **Részletek** visszavisz a tesztesetekhez, mért tervekhez és a teljes definíció előnézetéhez. A **Teljes rutinmódosítás előnézete** külön, átméretezhető ablakot nyit: balra a változások rövid összefoglalója, jobbra a teljes definíció látható. A teljes módosított SELECT zöld kiemelést kap; a formázás csak a megjelenítést érinti. A **Kijelölt módosítások mentése** külön, kifejezett művelet; a vizsgálat nem ment automatikusan.

Csak az aktuális definícióhoz és tesztértékekhez tartozó sikeres, nem üres eredménnyel is igazolt mérések menthetők. A hiányos, nem tesztelt, sikertelen, csak üres eredményt adó és már mentett rutinokat nem lehet mentésre kijelölni. Minden rutin külön tranzakcióban mentődik; egy sikertelen mentés nem vonja vissza a korábbi sikereseket. Megszakításkor a további rutinok mentése nem indul el, a visszaigazolt mentések megmaradnak. Bizonytalan véglegesítés után az érintett rutint újra kell tölteni.

A tesztértékek csak a külön SELECT-futtatásokhoz tartoznak; a rutin definíciójában megmaradnak a paraméterek. A hiányos eseteket mérés előtt ki kell tölteni vagy törölni. Tömeges méréskor jelezzük a hiányos tesztesetek miatt kimaradt rutinok számát.

A tesztérték-javaslás a felismerhető paraméter–oszlop kapcsolatok alapján kis adatmintát kér az érintett táblákból. Egy mintalekérdezés egy táblából, JOIN nélkül legfeljebb három sort olvas; megtartja az adott táblához tartozó egyszerű szűréseket. Felhasználja a megadott kiinduló értékeket és a rutin egyszerű alapértékeit is; a teljes eredeti SELECT-et nem futtatja. Rutinonként egy új tesztesetet javasol, a meglévő teszteseteket megőrzi. Ezek még nem ellenőrzött jelöltek: a tényleges találatot és az eredményegyezést csak a külön elindított mérés vizsgálja. Egy mintalekérdezés 2, a teljes keresés rutinonként 30 másodpercet kap. Az időtúllépést, zárolást és értékátalakítási hibát külön jelzi. A sikertelen keresés nem bizonyítja, hogy nincs megfelelő adat.

A szövegkeresésekhez is tud mintát ajánlani: például `note ILIKE '%' || p_note_fragment || '%'`, `name LIKE p_prefix || '%'` vagy `name LIKE p_pattern` esetén az azonosított oszlop egy értékéből készít keresési mintát. Az adatban lévő `%`, `_` és `\` karaktereket escape-eli, az idézőjeleket SQL-literálként kezeli. Közvetlen text/varchar paramétert, illetve egyetlen ilyen paraméter és `%` elő-/utótag összefűzését ismeri fel. Az oszlop és a paraméter azonos `lower`/`upper` átalakítása is támogatott, például `lower(coalesce(notes, '')) LIKE '%' || lower(p_note_fragment) || '%'` esetén. A `NOT LIKE`, több paraméterből vagy fix szövegrészekből összeállított minta és az egyéni `ESCAPE` nem tartozik ebbe a felismerésbe; ezeknél kézi tesztérték szükséges lehet.

## Mit vizsgálunk és mit mentünk?

A program a támogatott statikus SELECT-eket emeli ki az SQL- és PL/pgSQL-rutinokból. Nem hívja meg a teljes függvényt vagy eljárást, és nem hoz létre külön tesztadatbázist.

A helyi változótól, rekordmezőtől, módosított paramétertől vagy a rutin közben előállított adatállapottól függő SELECT-eket nem futtatjuk önállóan. Ide tartozhatnak az ideiglenes táblák és a rutin által módosított táblák is. A nem támogatott paramétertípusokat már előkészítéskor jelezzük. A PL/pgSQL `SELECT ... INTO változó` alakból csak az olvasó részt emeljük ki; a változóba írást nem futtatjuk.

A rutinos mérés olvasási tranzakciót és külön szintaktikai, illetve adatbázis-metaadat-ellenőrzéseket használ. Az író utasítások, író WITH-részek és nem ellenőrizhető végrehajtási környezetek kimaradnak. Ezeket a védelmeket a sima EXPLAIN-folyamattól szándékosan külön kezeljük.

A közös SQL- és rutinmérőben a két teljes eredmény összehasonlítása 120 másodpercet kap. Egy bemelegítő vagy mért SELECT szerveroldali korlátja 60 másodperc; a kliens további 5 másodpercet vár a szerver válaszára. Az oszlopadatok lekérése és a metaadat-műveletek külön, 10 másodperces keretet használnak. A teljes mérési keret a két bemelegítés és az összes mérési pár idejéből számolódik, előkészítési és lezárási tartalékkal: öt párnál 16 perc 35 másodperc. Ez felső korlát, nem kötelező várakozás; a megszakítás végig használható. A gyors optimalizálási munkafolyamat ehhez további két percet kap. Új lépésenkénti mérés nem indul; a korábbi előzményekben tárolt lépésmérések továbbra is visszaolvashatók és PDF-be exportálhatók. A hibajelzés megnevezi az érintett lépést, és megkülönbözteti az időkorlátot, a zárolást és a kapcsolathibát. Ha az eredményellenőrzés már elkészült, azt egy későbbi mérési hiba után is megőrizzük. A rutin mentéséhez az eredményegyezés és a teljes ismételt mérés egyaránt szükséges.

Az eredményellenőrzés a sorokat és azok ismétlődéseit hasonlítja össze; a sorrendet nem ellenőrzi. Az ismételt mérés 5 mérési párt használ, és a középső futásidőt mutatja. Két üres eredményből nem értékeljük a gyorsulást. A rutin mentéséhez minden módosított SELECT eredményének egyeznie kell, és mindegyikhez kell legalább egy nem üres teszteset. A részben mérhető rutin teljes módosítása nem menthető, amíg minden módosított SELECT ellenőrzése nem teljesül.

Mentéskor újra ellenőrizzük a rutin aktuális definícióját, azonosítóját és az átírás feltételeit. A módosítás külön tranzakcióban történik. A SELECT-tesztek a megadott értékekre vonatkoznak; nem igazolják a teljes rutin működését vagy minden bemenetre a gyorsulást.

### Paraméteres dátumfeltételek

A támogatott minták között szerepel a dátumra alakítás, az évkivonás és a `date_trunc` paraméteres összehasonlítása. Például:

```sql
-- Eredeti feltétel
order_date::date = p_day

-- Javasolt tartomány
order_date >= p_day::date
AND order_date < p_day::date + 1
```

A rövid alak véges dátumot feltételez, amelyhez még hozzáadható egy nap. Az éves paraméteres feltétel is közvetlen tartományt kap:

```sql
-- extract(year FROM order_date) = p_year helyett
order_date >= pg_catalog.make_date(p_year, 1, 1)
AND order_date < pg_catalog.make_date(p_year + 1, 1, 1)
```

Az éves egyszerű forma támogatott paramétertartománya 1–9998, illetve NULL. A korábbi generátor ismert CASE-es napi és éves tartományait az újragyűjtés felismeri és egyszerűsítésre ajánlja; egyedi CASE-logikát nem bont fel. A `date_trunc` paraméteres védelme megmarad: például egy hónap közepére mutató paraméter nem cserélhető egyszerűen egy onnan induló hónapos tartományra.

A rutinkártya javasolt SELECT-je a kiemelt lekérdezés; a teljes definíció előnézete tartalmazza a környező rutinlogikát is. Az átírás megtartja az ORDER BY és LIMIT részeket, a visszaillesztés pedig az IF/RAISE ellenőrzéseket és a RETURN QUERY utasítást.

Típus nélküli ISO literál is megadható, például `order_date::date = '2024-01-01'` vagy `date_trunc('month', order_date) = '2024-01-01'`. A `date_trunc` időzóna nélküli ISO időbélyeget is elfogad, ha pontos időszakkezdő. A kétértelmű dátumformátumokat és időzónás szövegeket nem alakítjuk át; az oszloptípus ellenőrzése megmarad.

## Átírások és elemzési bizonyítékok

Az adatbázisos SQL-előkészítés a kulcsokra és NULL-feltételekre épülő szabályokhoz is lekéri a szükséges metaadatokat. A séma nélküli `FROM orders` az alkalmazás kapcsolatának keresési útvonalán oldódik fel. A javaslat a feloldott sémát is tartalmazza; mérés előtt az eredeti név feloldását és az átírás feltételeit újra ellenőrizzük. Metaadat nélkül vagy bizonytalan névfeloldásnál ezek a szabályok nem találgatnak.

A rutinok előkészítése ugyanennek a szolgáltatásnak a rutinokra korlátozott változatát használja. A kulcsokra épülő relációs átírásokhoz itt a forrásban is sémával megadott táblák szükségesek: a rutin későbbi hívója más keresési útvonalat használhat. A többi támogatott átírás ettől függetlenül megmarad. Egyedi és tömeges kereséskor azonos előkészítés történik; ez nem futtatja a rutin SELECT-jeit.

A Cartesian-felismerés a vesszővel felsorolt közvetlen táblák egyszerű WHERE-feltételeit is vizsgálja. Például `FROM a, b WHERE a.x > 5` esetén jelzi a hiányzó kapcsolat lehetőségét. Az AND/OR feltételágakat külön figyelembe veszi; bizonytalan oszlopfeloldást, összetett függvényeket és explicit JOIN-fákat nem értékel automatikusan ezzel a szabállyal.

A DISTINCT és a sorrend nélküli LIMIT tájékoztató megfigyelés, önmagában egyik sem hiba. A megfelelő SQL-találathoz a részletekben hozzárendeljük az elérhető oszlop-, kulcs- vagy kifejezésindex-adatokat. Egy index puszta létezése nem bizonyítja, hogy gyorsítja a lekérdezést.

A választható DISTINCT → ROW_NUMBER átírás az EXTRACT kimenetéhez explicit nevet kér, például `EXTRACT(YEAR FROM ordered_at) AS order_year`. Így nem függ a PostgreSQL-verzió által választott alapértelmezett oszlopnévtől.

Az új aggregálási, GROUP BY-, belső rendezési, UNION ALL- és CTE-szabályok pontos feltételei, a külön mérhető JOIN-alternatívák és a manuális minták: [további átírások](docs/additional-rewrites.md).

## Kódszerkezet

| Projekt | Feladat |
| --- | --- |
| Core | Modellek, elemzési szabályok, tervmagyarázatok, tudástár és kvíz |
| Infrastructure | PostgreSQL, SQL AST és átírások, mérés, rutinok, fájlkezelés és PDF |
| Desktop | Aktuális WPF-felület, ViewModelek, parancsok és közös vezérlők |
| Tests | Core- és Infrastructure-tesztek, PostgreSQL-integrációk |
| Desktop.Tests | Windows WPF-nézetek, kötések, navigáció és képernyőképek |

A rutinok közös folyamatát a `RoutineOptimizationService`, a kijelölt rutinok háromlépéses munkamenetét a `RoutineBatchViewModel` kezeli. Az átíró szabályok regisztrációja a `SqlRewriteRuleFactory`, a felületi elemzőszolgáltatások összeállítása az `AnalysisServiceFactory` feladata. A fájlmentések közös ideiglenesfájl-kezelését az `AtomicFileWriter` végzi.

## Automatikus ellenőrzés

```sh
# Core és Infrastructure
dotnet test SqlPlanVisualizer/SqlPlanVisualizer.Tests/SqlPlanVisualizer.Tests.csproj -c Release

# WPF-nézetek Windowson
dotnet test SqlPlanVisualizer/SqlPlanVisualizer.Desktop.Tests/SqlPlanVisualizer.Desktop.Tests.csproj -c Release
```

A PostgreSQL-integrációkhoz a `SQLPLAN_METADATA_TEST_CONNECTION` környezeti változóban külön, tesztelésre használható adatbázis-kapcsolatot kell megadni. Ez a fejlesztői tesztcsomag feltétele, nem az alkalmazás rutinméréséé. A tesztek saját tesztobjektumokat hoznak létre és törölnek; ne éles adatbázison futtasd őket.

A [GitHub Actions folyamat](.github/workflows/build-and-test.yml) Linuxon PostgreSQL 16 és 18 tesztadatbázissal futtatja a teljes Core/Infrastructure csomagot, Windowson a teljes WPF- és ViewModel-csomagot, valamint a platformfüggő UTF-8/PLpgSQL regressziókat. A felületi logika és a WPF-vezérlők tesztjei ugyanabban a Windows-projektben találhatók. A felületi tesztek képernyőképei és az eredményfájlok a futás mellékleteiben találhatók.

[2026. decemberi kódáttekintés és egyszerűsítések](CODE_REVIEW.md)

## Szabálycsoportok

A Core közös `RuleCatalog` katalógusa a szabályazonosítóhoz funkcionális családot (például szűrés, táblakapcsolat, aggregáció, allekérdezés), alkalmazási módot és offline átírási lehetőséget társít. A régi megfigyelési szerződések és a tudástári szakmai magyarázatok változatlanul megmaradnak. A Tudástárban a témakör, szabálycsoport és alkalmazási mód együtt szűrhető, külön választhatók az offline is javasolható átírások. Az átírási lépések részletei megjelenítik a besorolást.

- Az automatikus átírás AST-feltételek mellett készül; nem bizonyított gyorsulás vagy minden bemenetre igazolt eredményazonosság.
- A feltételes átírás típus- vagy relációs metaadatot igényel. A típusfüggő alak offline feltételes javaslatként elkészülhet, de a kulcsokra/NULL-adatokra épülő négy szabály nem.
- A külön mérhető alternatíva (DISTINCT → ROW_NUMBER) offline csak az AST-ből feloldható kimenetnél ajánlható; a csillag kibontásához metaadat kell.
- A felhasználói döntést igénylő kísérleti változatok külön maradnak; offline nem kínáljuk őket. A diagnosztikai találat megfigyelés, nem önálló átírási szabály.
- Az összevont variáns a tényleges lépések feltételeit örökli.

A `SqlRewriteRuleFactory` a katalógusban rögzített, korábbi sorrendben regisztrálja a katalógus átíró szabályait. A típusellenőrzések és a relációs metaadatot igénylő szabályok listája ugyanebből a katalógusból származik.

## Kódkarbantartás és külső megoldások

Az aktuális egyszerűsítéseket, a megtartott ellenőrzéseket és a csomagok forrásait a [code review](CODE_REVIEW.md) foglalja össze. A felületi parancsokat és tulajdonságértesítéseket a [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) biztosítja (MIT).
