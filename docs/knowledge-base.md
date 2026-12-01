# Interaktív tudástár — 40 téma, 120 példa

Ág: `feature/interactive-knowledge-base`, alapja: `feature/educational-rule-expansion`.

## Használat

- Főablak → **Tudástár**: külön, átméretezhető ablak, kereső és kategóriaszűrő.
- Az SQL-megfigyelésekben és az elemzési összegzésben a támogatott találat mellett **Magyarázat és példa** nyílik.
- A tervcsomópont részleteinél **Hogyan olvassam a sorszámokat?**, illetve a becslési találatból közvetlen cikkhivatkozás érhető el.
- A kereső ékezet nélkül és több szóval is működik. A közvetlen cikknyitás törli a keresési szűrést, hogy ne maradjon rejtve a keresett cikk.
- Az ablakot újra használjuk; több kattintás nem hoz létre egymásra halmozott tudástárablakokat.

## Tartalom

A katalógus **40 témát és 120 léptethető példát** tartalmaz négy kategóriában. A keresés és a kategóriaszűrő a találati témák és példák számát is mutatja.

| Téma | Kategória | Példák |
|---|---|---:|
| LEFT JOIN: hová tűntek a pár nélküli sorok? | SQL jelentése | 3 |
| BETWEEN: éjfélig vagy a nap végéig? | SQL jelentése | 2 |
| Becsült és tényleges sorok: mit jelent az eltérés? | Végrehajtási terv | 3 |
| NOT IN és NULL: miért tűnik el minden találat? | SQL jelentése | 3 |
| NULL: egyenlőség, különbözőség és hiányzó érték | SQL jelentése | 4 |
| DISTINCT vagy EXISTS: miért ismétlődik az ügyfél? | SQL jelentése | 3 |
| COUNT, SUM és NULL: mit számolunk valójában? | SQL jelentése | 3 |
| UNION és UNION ALL: az ismétlések ára és jelentése | SQL jelentése | 3 |
| OR átírása UNION-ra: az átfedés csapdája | SQL jelentése | 3 |
| DISTINCT ON: melyik sor maradjon meg? | SQL jelentése | 3 |
| Lapozás: OFFSET vagy az utolsó látott kulcs? | SQL jelentése | 3 |
| LOWER/UPPER: őrizd meg a keresés jelentését | Szűrés és indexelés | 3 |
| LIKE: részszöveg, kezdőszöveg vagy pontos érték? | Szűrés és indexelés | 3 |
| Dátumfüggvény helyett tartomány: hónap és év | Szűrés és indexelés | 3 |
| Számítás és típusváltás a szűrésben | Szűrés és indexelés | 3 |
| IN, ANY és OR: olvashatóság és NULL | SQL jelentése | 3 |
| COUNT > 0 vagy EXISTS: kell a darabszám? | SQL jelentése | 3 |
| Korreláló alkérdés: előre összesítés vagy ismétlés? | SQL jelentése | 3 |
| WHERE és HAVING: sorokat vagy csoportokat szűrsz? | SQL jelentése | 3 |
| Ablakfüggvény: futóösszeg és azonos rendezési értékek | SQL jelentése | 3 |
| Seq Scan vagy Index Scan: mikor melyik indokolt? | Végrehajtási terv | 3 |
| Összetett index: milyen sorrendben legyenek az oszlopok? | Szűrés és indexelés | 3 |
| Részleges index: csak az érdekes sorok indexelése | Szűrés és indexelés | 3 |
| Index Only Scan: miért nyúl mégis a táblához? | Szűrés és indexelés | 3 |
| Bitmap Scan: jelöltek, pontos és lossy lapok | Végrehajtási terv | 3 |
| Sok kiszűrt sor: hol történik a felesleges munka? | Végrehajtási terv | 3 |
| Nested Loop, Hash Join, Merge Join: három munkamódszer | Végrehajtási terv | 3 |
| Join Filter: sok sorpárt vizsgálunk, keveset tartunk meg | Végrehajtási terv | 3 |
| Rendezés: memória, lemez és top-N | Végrehajtási terv | 3 |
| Hash és HashAggregate: mikor lesz több menet vagy lemez? | Végrehajtási terv | 3 |
| CTE: közös eredmény vagy szűrési akadály? | Végrehajtási terv | 3 |
| Buffers: találat, olvasás és ideiglenes adat | Végrehajtási terv | 3 |
| Idő és loops: miért nem adható össze a fa? | Végrehajtási terv | 3 |
| Párhuzamos terv: tervezett és tényleges dolgozók | Végrehajtási terv | 3 |
| Tervezés és JIT: hol telik az idő? | Adatbázis és mérés | 3 |
| Adatbázis-megfigyelés: statisztika nem ítélet | Adatbázis és mérés | 3 |
| Keresztszorzat: honnan lett ennyi sor? | SQL jelentése | 3 |
| NATURAL JOIN: rejtett kapcsolat az oszlopnevekben | SQL jelentése | 3 |
| SELECT *: mely oszlopokra van valóban szükség? | SQL jelentése | 3 |
| Opcionális szűrés: üres paraméter és külön tervek | SQL jelentése | 3 |

A 69 futtatható SQL-példa kimenetét valódi PostgreSQL ellenőrzi, a duplikált és NULL sorokat is megőrizve. Az új SQL-példák önálló VALUES-alapú adatokkal futnak; az első két cikkhez a teszt hozza létre a bemutatott három mintatáblát. Az üres eredményt a felület külön kiírja. Minden új cikkben van megértést ellenőrző kérdés és válasz, ellenpélda vagy alkalmazási korlát, valamint a saját EXPLAIN-ben vizsgálandó adatok leírása.

A **48 terv-/helyzetpélda és 3 sorbecslési példa szerkesztett szemléltetés**, nem mért optimalizálási eredmény. A feliratok ezt megkülönböztetik az ellenőrzött SQL-eredményektől. A közös skálájú sávok az adott példán belül hasonlíthatók össze, egységgel és számszerű értékkel. A hiányzó mezőt nem tekintjük nullának; a nulla értékű sávhoz is tartozik olvasható szám. Az összesített és részadatokat nem szabad automatikusan összeadni.

A példák megnyitása és váltása nem hajt végre SQL-t, nem csatlakozik adatbázishoz. A tananyag offline működik. A PostgreSQL 18 dokumentációjának verziózott forráslinkjei csak kattintásra nyílnak a böngészőben. Egy tudástári cikk megléte nem jelenti új felismerési vagy átírási szabály implementálását: a meglévő találatokhoz a `RuleIds` kapcsolja a megfelelő tananyagot.

## Bővíthetőség

A tartalom a Core projekt `Knowledge/Content/*.json` fájljaiban található, beágyazott erőforrásként. Új cikk a meglévő táblás, idővonalas, becslési vagy általános metrikasávos megjelenítéssel új tartalomfájlból felvehető; a `RuleIds` lista adja a találati kapcsolatokat. A `plan` megjelenítés `MetricTitle`, `MetricUnit` és `Metrics` (Label/Value) adatokat használ; a Sql mező itt nem futtatható, szemléltető terv- vagy helyzetrészlet. Új ábratípushoz külön megjelenítési támogatás szükséges.

A katalógus ellenőrzi az egyedi cikk- és szabályazonosítókat, a példák meglétét, a táblák oszlopszámát, a véges ábraértékeket és a HTTPS-forrásokat. A szócikkeket nem tölti le hálózatról.

## Ellenőrzések

- Katalógus, keresés, ékezetek, több keresőszó, SQL-szintaxis, találati hivatkozások.
- Valódi PostgreSQL-teszt: az összes futtatható SQL-példa eredménye egyezik a megjelenített sorokkal (sorrendtől függetlenül).
- Windows WPF-teszt: valamennyi cikk és példa megjelenítése, keresés, szűrés, újranyitás és szűkebb ablakméret.
- GitHub Actions Windows-artefaktum: minden cikkhez renderelt PNG, a metrikasávos cikkekhez külön diagramnézet is a `knowledge` könyvtárban, a teszteredmények mellett.

## Olvashatóbb felület

A témalistában rövid bevezető is látszik, a szűrők egy gombbal törölhetők. A cikkekben külön fület kaptak a **Példák és eredmények**, az **Értsd meg a hátterét** és a **Források** részek. A mintatáblák összecsukhatók. A 40 téma és 120 példa változatlanul elérhető; a felület átrendezése nem változtat a magyarázatok szakmai tartalmán.

A saját adatbázisos kipróbáláshoz lásd a [60 lekérdezéses kézi tesztcsomagot](../examples/manual-regression/README.md).
