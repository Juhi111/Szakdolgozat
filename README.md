## Eredményellenőrzés és ismételt mérés

Az SQL-javaslatok ablakában az **Ellenőrzés és ismételt mérés** ellenőrzi a visszaadott sorokat, majd alapértelmezésben öt mérési pár mediánját mutatja (gyors próbánál három párét). A részletes minták és az ellenőrzés eredménye PDF-be is menthető. [Használat és korlátok](docs/rewrite-verification-benchmark.md).

# SqlPlanVisualizer – PostgreSQL lekérdezéselemző

WPF asztali alkalmazás SQL-antiminták és PostgreSQL EXPLAIN-tervek vizsgálatához. SQL- és JSON-fájlokat elemez, vagy megadott adatbázisból kér tervet. A támogatott SQL-átírások külön kipróbálhatók és összehasonlíthatók; az összegzés PDF-be menthető.

## Indítás

- Windows és .NET 8 SDK; Visual Studióban a .NET asztali fejlesztési komponens szükséges.
- Nyisd meg a `SqlPlanVisualizer/SqlPlanVisualizer.sln` megoldást, és a `SqlPlanVisualizer.Desktop` legyen az induló projekt.
- Parancssorból: `dotnet run --project SqlPlanVisualizer/SqlPlanVisualizer.Desktop`.
- Az első buildhez internet szükséges a NuGet-csomagok letöltéséhez.
- Adatbázis-kapcsolat nélkül is használható az SQL/EXPLAIN-fájlok elemzése. Élő tervlekéréshez elérhető PostgreSQL és megfelelő jogosultság kell.

A Core tartalmazza a modelleket és szabályokat, az Infrastructure az adatbázis-, fájl- és PDF-műveleteket, a Desktop a WPF-felületet. A platformfüggetlen tesztek Linuxon is futnak; a WPF-alkalmazás Windowsra készült.

[Adatbázis-hozzáférés és működési korlátok](docs/database-access.md) · [Automatikus tesztelés](docs/continuous-integration.md) · [Technikai hibanapló](docs/diagnostic-logging.md)

## Funkciók és fejlesztési részletek

- [Gyors munkamenet, menüsor, egygombos mérés és felületürítés](docs/quick-workflow.md)
- [Gyors optimalizálási felület: rutinbejárás, tudástár, kvíz, diagnosztika, offline elemzés és előzmények](docs/preview-rebuild.md)
- [Rutinmódosítás: előnézet, paramétermegőrzés és tranzakció](docs/routine-updates.md)

SZTE Szakdolgozat


## SQL–EXPLAIN összekapcsolás

- [Működés, támogatott kapcsolatok és korlátok](docs/combined-analysis.md)
- [Felületi tesztek: SQL–JSON mintapárok](examples/combined-analysis/README.md)


## A gyors felület használata

A **Javasolt SQL** fül minden javaslatánál az **SQL letöltése (.sql)** gomb az adott változat formázott SQL-jét menti UTF-8 fájlba. Az opcionális változatok külön is menthetők.

Az **Archív** menüben az **Offline elemzés** és a **Mentett előzmények** érhető el. Az aktuális SQL- és tervmegfigyeléseket a **Részletek → Elemzési megállapítások** mutatja; ezek megnyitása nem indít új futtatást.

A függvény- és eljáráskereső üres névvel csak olyan rutinokat listáz, amelyekhez a jelenlegi szabályok átírási javaslatot találnak, és van önállóan mérhető SELECT-jük. A teljesen nem mérhető rutinokat kihagyjuk; név szerinti kereséssel a definíciójuk és az indoklásuk továbbra is megnézhető. A szűréshez a definíciókat olvassuk és elemezzük, ezért a keresés nagyobb rutinkatalógusnál tovább tarthat. Névvel vagy névrészlettel a korábbi keresés működik, így az át nem írható rutin is megnyitható. Kapcsolat nélkül, illetve sikertelen lekérésnél a kereső kiemelt üzenetet ad.

A **Rutinok** fül **Átírható rutinok keresése** gombja a tömeges munkához készít új javaslatlistát. A korábbi lista teszteseteit és méréseit lecseréli; a rutint nem futtatja és nem módosítja. A SELECT-ek mérése és a definíció mentése külön indítható. Az egyedi rutin megnyitása sem indít mérést; tesztértéket csak ezen a közös munkafelületen kell megadni. A teljes javasolt definíció felett a **Mi változott?** röviden összefoglalja az átírásokat.

## SQL- és PL/pgSQL-rutinok SELECT-jeinek optimalizálása

Az egyenkénti és a tömeges rutinoptimalizálás ugyanazt a folyamatot használja. A program kiemeli a támogatott, statikus SELECT-eket, elkészíti az átírásukat, majd külön kérésre összeveti az eredeti és a javasolt lekérdezés eredményét és futásidejét. A mérés a kiválasztott adatbázison történik; külön tesztadatbázist nem hoz létre, és nem hívja meg a teljes függvényt vagy eljárást.

A mérés nem futtat INSERT, UPDATE, DELETE, SELECT INTO táblalétrehozást vagy író WITH-részt, ideiglenes táblán sem. A helyi változótól, rekordmezőtől, módosított paramétertől vagy a rutin közben előállított adatoktól függő SELECT-eknél megjelenik a kihagyás oka. Saját függvények, nézetek, partíciók és egyéb, nem ellenőrizhető végrehajtási környezetek mérése szintén kimarad. A PL/pgSQL `SELECT ... INTO változó` alakból csak az olvasó lekérdezést emeljük ki; a változóba írást nem futtatjuk.

A megadott tesztértékeket csak a mérés használja. A rutin előnézetében és mentett definíciójában megmaradnak a paraméterek. A **Mért tervek megnyitása** az adott SELECT eredeti és javasolt tervét mutatja. A definíció mentése külön művelet, és csak minden módosított SELECT sikeres ellenőrzése után engedélyezett. Ez a megadott értékekkel vizsgált SELECT-ek eredménye, nem a teljes rutin működésének vagy gyorsulásának igazolása.

A **Tesztértékek javaslása** gomb az érintett táblákból keres néhány használható értéket. Az egyértelmű oszlopfeltételeket, dátumtartományokat és évfeltételeket követi, majd az eredeti SELECT első sorának lekérésével ellenőrzi a jelöltet. A legfeljebb három javaslat új tesztesetként jelenik meg; a már beírt értékek megmaradnak. A javaslat mellett látható, mely SELECT-ekhez talált sort. Ezután külön indítsd az **Ellenőrzés és mérés** műveletet.

A **Tesztesetek javaslása mindhez** ugyanezt a keresést futtatja végig sorban az összegyűjtött rutinokon. Egy sikertelen keresés után folytatja a következővel; megszakításkor az addig hozzáadott tesztesetek megmaradnak. Nem indít mérést és nem ment rutint.

Minden megadott tesztesettel minden módosított SELECT-et külön ellenőrzünk és mérünk (3 vagy 5 mérési párral). A hiányos eseteket előtte ki kell tölteni vagy törölni. Tömeges méréskor csak a teljesen kitöltött rutinokat futtatjuk; a kimaradók számát jelezzük.

A keresés csak olvas, kis mintát használ, és rutinonként 30 másodperces időkorlátja van. Egy adatmintavétel 2, az eredeti SELECT próbája 5 másodpercet kap. Az üzenet külön jelzi az időtúllépést, zárolást és értékátalakítási hibát. Ha egy paraméter kapcsolatát nem lehet felismerni, a megadott értéket vagy a rutin egyszerű alapértékét használja; hiányzó értéknél kézi kitöltést kér. A sikertelen keresés nem jelenti azt, hogy nincs megfelelő adat. Két üres eredmény önmagában nem engedélyezi a rutin mentését: minden módosított SELECT-hez kell legalább egy nem üres, egyező teszteset. Az üres határesetek emellett megtarthatók, de ezeknél nem jelenítünk meg gyorsulási százalékot.

A dátumos szabályok ismert típusú paraméterekkel is működnek: például `date(order_date) BETWEEN p_date_from AND p_date_to`, `EXTRACT(YEAR FROM order_date) = p_year`, illetve `date_trunc` és dátumparaméter összehasonlítása. A paraméternevek megmaradnak. A dátumra alakításos minta alapértelmezésben közvetlen tartományt készít: `order_date >= p_day AND order_date < p_day + 1`. Ez véges dátumparamétereket feltételez, amelyekhez még hozzáadható egy nap; az `infinity` értékek nem támogatottak. Külön timestamp-konverzió nem szükséges. A korábbi generátor CASE-es dátumtartományait az újragyűjtés is felismeri, és felajánlja a rövid alakot. Csak a teljes ismert mintát egyszerűsíti; az egyedi CASE-logikát nem bontja fel. A SELECT-ek ellenőrzése és a rutin mentése ezután is külön lépés. Időzónás oszlopoknál a helyi nap határait külön ellenőrizni kell. Az évkivonás és a `date_trunc` szabálya szokatlan paraméterértékeknél továbbra is az eredeti feltételre vált vissza. Az átírás nem minden végrehajtási tervben gyorsabb, ezért a felület a mért eredményt mutatja.

## Mentett adatbázis-kapcsolatok

Az **Adatbázis → Kapcsolat beállítása…** ablakban a kapcsolati beállítások becenévvel menthetők.

1. Adj nevet a kapcsolatnak, és töltsd ki a szervert, portot, adatbázist, felhasználónevet, sémát és TLS-beállítást.
2. A **Profil mentése** gomb jelszó és kapcsolatteszt nélkül ment. A kijelölt profil módosítható és átnevezhető; másik profilhoz válaszd az **Új profil** gombot. A nevek kis- és nagybetűtől függetlenül egyediek.
3. Következő indításkor válassz a **Mentett kapcsolatok** listából. A beállítások kitöltődnek, a jelszómező üres. Add meg a jelszót, majd válaszd a **Kapcsolat használata** gombot.
4. A **Kijelölt profil törlése** megerősítés után törli a mentést. Ez nem felejti el a már használatra kiválasztott, memóriában tárolt kapcsolatot.

A profilok helye: `%LOCALAPPDATA%\SqlPlanVisualizer\database-connections.json`.
A fájl verziózott JSON, jelszót nem tartalmaz. A jelszó csak a futó alkalmazás sessionjében marad meg.
A mentés ideiglenes fájlon keresztül történik. Hibás vagy nem támogatott profilfájlt az alkalmazás nem ír felül; javítás után a **Lista újratöltése** gombbal lehet újra próbálkozni.

Kézi ellenőrzés Windows alatt: ments egy profilt, indítsd újra az alkalmazást, töltsd vissza, és ellenőrizd a mezőket és az üres jelszómezőt. Próbálj átnevezést, azonos névvel másik profil mentését, profilváltást beírt jelszó után, majd törlést. A profilváltásnak törölnie kell a jelszómezőt; a Mentés önmagában nem változtatja meg az aktív sessiont.

## Adatbázisos tervlekérés és tesztek

Az **Adatbázis** menüben külön művelet a becsült terv lekérése és a SELECT-et végrehajtó mért terv lekérése. Futás közben mindkét menüpont letiltott, az állapotsor folyamatjelzőt mutat. Az Üzenetek fül rögzíti az indulást és az eredményt; szerverhiba esetén a PostgreSQL hibakódját és üzenetét is. A terv betöltése nem indít automatikus elemzést.

A tesztek három projektben vannak:

- `SqlPlanVisualizer.Tests`: Core/Infrastructure tesztek, Linuxon és Windowson futtathatók.
- `SqlPlanVisualizer.Desktop.Tests`: a tényleges Desktop projektre hivatkozó ViewModel- és parancstesztek, Windows és .NET 8 Desktop runtime szükséges a futtatásukhoz.
- `SqlPlanVisualizer.ViewModels.Tests`: az új felület tényleges ViewModel-forrásait és tesztjeit linkelő, Linuxon is futó készlet. A natív fájlválasztót helyettesíti; a WPF-nézeteket továbbra is a Windows-projekt ellenőrzi.

Windows alatt a teljes készlet:

```sh
dotnet test SqlPlanVisualizer/SqlPlanVisualizer.sln
```

Linux alatt:

```sh
dotnet test SqlPlanVisualizer/SqlPlanVisualizer.Tests/SqlPlanVisualizer.Tests.csproj
```

Kézi ellenőrzés: válassz kapcsolatot, tölts be egy SELECT-et, és kérj becsült, majd mért tervet. A mért tervben legyen Actual Rows/Actual Loops, a javaslatok csak az Elemzés után jelenjenek meg. Hibás táblanévvel ellenőrizd, hogy a hiba megjelenik az Üzenetek fülön, és a korábbi terv megmarad.

## Terv eredete és automatikus párosítás

Az adatbázisból lekért terv változatlan forráspillanatképet kap: az elküldött SQL, az utasítás eredeti sorszáma, a teljes SQL-dokumentum SHA-256 lenyomata, szerver/port, adatbázis, séma, felhasználó, a lekérés kezdő időpontja, valamint becsült/mért mód. Jelszó és connection string nem kerül ebbe az objektumba. A kapcsolat későbbi átállítása nem módosítja a korábban rögzített eredetet.

A lekérés továbbra is csak betölti a tervet. Az **Elemzés** után az Összegzés fül automatikusan kiválasztja és párosítja a terv eredeti utasítását. Az **Összegzés készítése** gomb nyitja meg a jelentést; adatbázisos tervnél ehhez nem szükséges kézi párosítás. Másik utasításra váltva nem lehet téves párral jelentést készíteni.

Az ellenőrzés szándékosan szigorú: a dokumentum, az utasítás sorszáma és a kivágott SQL-szöveg is egyezzen. Azonos SQL-t tartalmazó két külön utasítás nem cserélhető fel. Bármilyen dokumentummódosítás után új terv szükséges, vagy az eredeti dokumentumot kell visszatölteni és újraelemezni. Újraelemzéskor az újonnan létrejött utasításobjektumokhoz is helyreáll a megfelelő párosítás.

JSON-fájlból betöltött tervhez csak a fájlnév és a betöltési idő ismert; nem következtetünk az eredeti adatbázisra, SQL-re vagy készítési időre. Itt megmarad a kézi párosítás. A korábban mentett, eredetadat nélküli előzmények továbbra is betölthetők.

Az eredetadat megjelenik az összegzésben, a PDF-ben és az előzmények **Terv eredete** fülén. A forrásfájlok mentésének kikapcsolásakor az eredetbe ágyazott SQL-t is elhagyjuk az előzményből; a metaadatok megmaradnak. A PDF továbbra sem exportálja automatikusan a teljes SQL-bemenetet.

Kézi ellenőrzés Windows alatt:
1. Egyetlen SELECT-re kérj mért tervet, majd indíts elemzést: az Összegzés fül automatikus párosítást jelezzen.
2. Két utasításos fájlban válaszd a másodikat, kérj tervet, majd elemezd újra: a második legyen kiválasztva.
3. Válassz másik utasítást: az összegzés létrehozását utasítsa el.
4. Cseréld le az SQL-t és elemezd: a régi tervet ne párosítsa hozzá. Az eredeti dokumentum visszatöltése és elemzése helyreállíthatja a párost.
5. Tölts be JSON-fájlt: az új terv eredete fájlos legyen, kézi párosítással.
6. Készíts PDF-et és előzményt; ellenőrizd az eredetadatokat, valamint kikapcsolt forrásmentés mellett az SQL hiányát az előzmény JSON-jából.

## SQL-javítási javaslatok – első változat

Az összegző ablak **SQL-javaslatok és összehasonlítás…** gombjával nyitható külön ablakban az eredeti utasítás mellett külön, kijelölhető/másolható SQL-változat jelenik meg. A javaslat előállítása nem módosítja a betöltött szöveget és nem futtat SQL-t. Külön gombokkal tervet kérhetsz vagy mérést indíthatsz (lásd alább).

Az első szabály az egy táblát közvetlenül olvasó SELECT felső szintű WHERE feltételében felismeri az `oszlop + egész = egész` és `oszlop - egész = egész` alakot, önállóan vagy AND alatt. Az átírás AST-klónon történik, a parser deparserével állítjuk elő és újraparszoljuk az SQL-t. Egy javaslat egy feltételt változtat meg; több találat esetén külön alternatívák keletkeznek. A megjegyzések kimaradnak, a formázás változhat. A konstansok és az eredmény az int32 tartományban maradnak.

Ezek **feltételes javaslatok**, nem bizonyítottan egyenértékű javítások. Ellenőrizni kell a beépített egész oszloptípust, a szokásos PostgreSQL-operátorokat és azt, hogy az eredeti művelet nem csordulhat túl. Az alkalmazás ebben a fázisban nem ellenőrzi az adatbázis oszloptípusait vagy értéktartományait. Az eredményazonosságot nem ellenőrzi; a külön indított mérések időadatait összehasonlítja. Szorzás/osztás, OR/NOT alatti feltétel, paraméter, cast, JOIN és CTE jelenleg nem támogatott átírási eset.

Kipróbálás:
1. Töltsd be az `examples/sql-rewrites/arithmetic-equality.sql` fájlt.
2. Válaszd ki a tesztadatbázis kapcsolatát és kérd le a tervet, majd nyomd meg az **Elemzés** menüpontot.
3. Nyisd meg az összegző ablakot: a javasolt SQL-ben `customer_id = 100` szerepel.
4. Az eredeti SQL maradjon változatlan. Több utasítás esetén csak az összegzéshez kiválasztott utasításból készül javaslat. Fájlból betöltött, kézzel párosított terv mellett is működik, mert az elemzett SQL-pillanatképből dolgozik.

Új átíráshoz implementáld az `ISqlRewriteRule` interfészt, majd add hozzá az összegző ViewModelben létrehozott `SqlRewriteService` szabálylistájához. A javaslatnak mindig tartalmaznia kell az eredeti és javasolt SQL-t, magyarázatot és alkalmazási feltételeket. Az elkészült összehasonlítás PDF-be menthető; az előzményfájlok továbbra is az eredeti elemzést tárolják.

### Javaslat tervlekérése és összehasonlítása

A külön javaslatablak **Futtatás és összehasonlítás** fülén válassz SQL-változatot, majd kérj becsült tervet vagy indíts mérést. A **Futtatás és mérés** megerősítést kér; a becsült lekérés nem kapcsolja be az ANALYZE módot. A futó lekérés megszakítható, az ablak bezárása is megszakítást kér. Egy ablakban egyszerre egy lekérés indítható.

Az eredeti tervnek az alkalmazásból, az eredeti SQL-hez lekért tervnek kell lennie. A kiválasztott szerver, port, adatbázis, séma és felhasználó egyezését ellenőrizzük. Fájlból betöltött vagy eltérő kapcsolathoz tartozó terv esetén előbb kérj új eredeti tervet. Ez a kapcsolatbeállítások egyezését igazolja, nem az adatbázis változatlanságát vagy fizikai szerverazonosságát.

A javasolt tervet külön tároljuk az ablakban, és a meglévő SQL-/tervelemző szolgáltatásokkal elemezzük. Egymás mellett látható a két tervfa, a tervezési és futási idő, a gyökér költsége és sorszáma, valamint a találatszámok; a javaslat részletes találatai lenyithatók. A főablak SQL-je, terve és eredeti elemzése nem változik. Új lekérés vagy másik javaslat választása lecseréli az ablak előző összehasonlítását.

Futásiidő-arány csak két mért terv pozitív, véges időadataiból készül. Külön időpontban végzett mérésekről van szó: az adatok, indexek, terhelés, cache és beállítások változhattak. Az **eredményazonosság továbbra sincs ellenőrizve**; a sorszámok vagy a találatszámok egyezése nem bizonyítja azt. A két változat ismételt, kontrollált mérése, eredményellenőrzése és az összehasonlítás előzménymentése még külön fejlesztés.

Felületi ellenőrzés Windows alatt: eredeti mért terv → Elemzés → Összegzés → javaslat kiválasztása → becsült lekérés (nincs időarány), majd megerősített mérés (időarány, ha mindkét idő pozitív). Ellenőrizd a megszakítást és azt is, hogy másik kapcsolat kiválasztása nem indít lekérést.


### Külön javaslatablak és teljes PDF

Az elemzési összegzés az eredeti találatokra összpontosít. A **SQL-javaslatok és összehasonlítás…** gomb külön ablakot nyit két füllel: **SQL-javaslatok**, illetve **Futtatás és összehasonlítás**. Egy összegzéshez egyszerre egy javaslatablak nyílik; újbóli kattintás aktiválja. Az ablak bezárása megszakítást kér a futó lekéréshez; az elkészült eredmény megmarad a hozzá tartozó összegzés élettartamáig.

A javaslatablak **Teljes összehasonlítás mentése PDF-be** gombja sikeres lekérés után használható. A PDF tartalmazza az eredeti elemzés megállapításait, az eredeti és a javasolt SQL teljes szövegét, az átírás feltételeit, a tervforrásokat, az idő-/költség-/találatszám-táblázatot, mindkét terv műveleteit és a javaslat részletes találatait. Az eredményazonosság ellenőrizetlen állapota és a mérés korlátai is szerepelnek. Nem a SELECT eredménysorait exportáljuk, hanem az EXPLAIN és az elemzés eredményeit.

Az összegző ablak meglévő PDF-gombja is hozzáfűzi a hozzá tartozó, jelenleg elkészült összehasonlítást, ha van ilyen. Mindig a kiválasztott javaslat utolsó sikeres eredményét exportáljuk; másik javaslat választása vagy új lekérés indítása törli az előző összehasonlítást. A mentés kezdetén rögzítjük az exportálandó eredmény referenciáját. A hagyományos és előzményből végzett PDF-export összehasonlítás nélkül továbbra is működik. A PDF tartalmazhatja az SQL-ben szereplő üzleti adatokat/literálokat; jelszót vagy connection stringet nem adunk hozzá.

## Bővített SQL-szabályok és átírások

Kilenc átíró szabálycsalád, három új SQL-felismerés és bővített COUNT-létezésvizsgálat áll rendelkezésre. A javaslatok a meglévő SQL-alternatíva ablakból próbálhatók ki.

- [Szabálylista, támogatott alakok és korlátok](docs/sql-rewrites.md)
- [Tíz SQL-példa a szakdoga_lab sémához](examples/sql-rewrites/expanded-rules.sql)

## Átírások típusfeltételeinek ellenőrzése

Adatbázisból lekért terv mellett az SQL-javaslatok ablakában ellenőrizhetők a dátumos, aritmetikai és LIKE-átírások oszloptípusai. Ismerten nem megfelelő típusnál a futtatás tiltott; az ellenőrzés pillanatképe az összehasonlító PDF-be is bekerül. [Működés és kipróbálás](docs/rewrite-metadata.md).

## Indexek és kulcsok lekérése

Az összegzésből nyitható külön ablakban megtekinthetők a terv tábláinak aktuális indexei, PK/UNIQUE kulcsai és a függvényes szűréshez vagy rendezéshez lehetséges meglévő indexek. [Működés, korlátok és felületi ellenőrzés](docs/index-metadata.md).

## Automatikus elemzési folyamat

A főablak alapértelmezése az adatbázisos EXPLAIN ANALYZE. Külön Offline mód használható fájlok elemzésére; a becsült terv az Elemzés → Elemzési beállítások menüben választható. Az **Elemzés indítása** automatikusan összefogja a tervlekérést, a metaadatokat és az összegzést. [Működés, metaadatok és tesztelés](docs/automatic-analysis.md).

## Automatikus build és tesztek

A GitHub Actions Linuxon a Core/Infrastructure tesztjeit, Windowson a Desktop buildjét és tesztjeit futtatja push és pull request után. [Használat és korlátok](docs/continuous-integration.md).


### Eredmények megőrzése és külön adatbázis-vizsgálat

- A főablak **Legutóbbi elemzés megnyitása** gombja új elemzés nélkül nyitja meg az utolsó eredményt. A tervmegfigyelések az eredményablakban érhetők el.
- A javaslatválasztó az automatikus és számozott kísérleti változatokat névvel, a módosításokkal azonosítja. A kiválasztott SQL külön lenyitható előnézetben olvasható.
- Változatváltás, sikertelen vagy megszakított újramérés nem törli a korábbi eredményt. A felirat mindig jelzi, melyik változat eredménye látszik; a már mért változatok eredménye visszaállítható. A tervnézet fülek között megőrzi a nagyítást és az összecsukott ágakat.
- Csak az aktuális SQL-hez alkalmazható kísérleti kártyák jelennek meg, az érintett SQL-résszel és a kockázat magyarázatával. A külön lépésmérés az aktuális változat sikeres ellenőrző mérése után használható. Automatikus és kísérleti módosításokat is mér: minden lépést az előző változattal hasonlít össze, a kísérleti lépések előtt megtartva az automatikus alapváltozat lépéseit. Egyetlen módosítás is mérhető. Az inaktivitás oka a gomb mellett olvasható.
- **Elemzés → Elemzési beállítások**: az általános adatbázis-vizsgálat külön bekapcsolható, megadható a séma. Ezek a beállítások az aktuális munkamenetre érvényesek. Alapértelmezésben kikapcsolt; az SQL átírásainak biztonsági metaadat-ellenőrzése ettől függetlenül megmarad.
- Az **Adatbázis-megfigyelések** eredményfülön a vizsgálat külön is indítható és megszakítható. Katalógusokat és tárolt statisztikákat olvas, nem vizsgálja végig az alkalmazás tábláinak sorait, nem hoz létre indexet és nem futtat ANALYZE-ot. Egy séma legfeljebb 64 olvasható tábláját vizsgálja, kétperces időkorláttal; a részlegességet jelzi. Nagy adatbázisban ez is időt és adatbázis-erőforrást igényelhet. A megállapítások nem jelentenek automatikus indexlétrehozási javaslatot.


### SQL-hez igazodó kísérleti panel és gyors mérés

A kísérleti panel az eredeti SQL vagy az automatikus alapváltozat ténylegesen támogatott alakjait vizsgálja. Csak alkalmazható kártyákat mutat, az érintett SQL-résszel és a jelentésváltozás magyarázatával. Nem sorolja fel állandóan mind a négy jelenlegi átírási képességet. Ha nincs alkalmazható lehetőség, ezt jelzi; a további SQL-megfigyelések kézi ellenőrzéshez megmaradnak. A képességek köre ettől nem bővült: DISTINCT, LOWER/UPPER, kezdő százalékjel és csillagos projekció támogatott alakjai módosíthatók.

A mérés alapértelmezésben öt pár; a **Gyors próba** három párt használ. Mindkettő megtartja az eredményellenőrzést, a bemelegítést és a váltakozó sorrendet, közös adatpillanatban. A mérések sorosan futnak, nem versenyeznek egymással az adatbázis erőforrásaiért. A felület jelzi az aktuális szakaszt, mérési párt és SQL-változatot. A gyors próba eredménye előzetes; a három pár tényleges száma és a módszer az eredményben is megmarad.


### Összekapcsolt tervnézetek

A **Hogyan változott a végrehajtás?** fülön bármelyik terv csomópontjára kattintva a másik fában is megjelöljük az azonosítható megfelelőket, kibontjuk az odavezető ágakat és odagörgetünk. Az összefoglaló az egyedi szerkezeti egyezést, a lehetséges megfelelést, a hasonló műveletcsoportot és a hiányzó megfelelőt külön jelzi. Az egyezés a művelettípust, a táblát, az elérhető séma/alias/index/feltétel adatokat és a gyermekek szerkezetét vizsgálja; nem bizonyít SQL-eredményazonosságot. Több hasonló műveletnél nincs önkényes egy-egy párosítás. A számszerű változások a kiválasztott tervek műveletadatai, nem a teljes gyorsulás oksági felosztása.


### Adatbázisos és offline munkafolyamat

Induláskor az **Adatbázisos mód** aktív: SQL betöltése → utasítás kiválasztása → kapcsolat beállítása → Elemzés indítása. Alapértelmezetten EXPLAIN ANALYZE fut, tehát a SELECT ténylegesen végrehajtódik; ezt a főablak külön jelzi. Az **Elemzés → Elemzési beállítások → Csak becsült terv** opció sima EXPLAIN-re vált (az aktuális munkamenetre). Ilyenkor nincs mért futásidő és tényleges sorszám.

Az **Offline mód** mutatja az EXPLAIN JSON betöltését és a fájlok kézi párosítását. SQL nélkül önálló tervelemzés, terv nélkül SQL-formai megfigyelések készülnek. SQL és terv együtt összekapcsolt összegzést és helyben előállított átírási javaslatokat ad. Offline eredményből nincs adatbázisos tervlekérés, metaadat-frissítés, általános adatbázis-vizsgálat vagy összehasonlító futtatás, korábban beállított kapcsolat esetén sem.

Munkamódváltáskor az SQL megmarad, a korábbi mód terve és a legutóbbi eredményt újranyitó hivatkozás törlődik; a már megnyitott eredményablakok önálló pillanatképek maradnak. A kapcsolat konfigurációját megtartjuk a későbbi adatbázisos használathoz. Folyamatban lévő elemzés vagy tervlekérés közben nem lehet munkamódot váltani.
