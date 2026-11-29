# Interaktív tudástár — első változat

Ág: `feature/interactive-knowledge-base`, alapja: `feature/educational-rule-expansion`.

## Használat

- Főablak → **Tudástár**: külön, átméretezhető ablak, kereső és kategóriaszűrő.
- Az SQL-megfigyelésekben és az elemzési összegzésben a támogatott találat mellett **Magyarázat és példa** nyílik.
- A tervcsomópont részleteinél **Hogyan olvassam a sorszámokat?**, illetve a becslési találatból közvetlen cikkhivatkozás érhető el.
- A kereső ékezet nélkül és több szóval is működik. A közvetlen cikknyitás törli a keresési szűrést, hogy ne maradjon rejtve a keresett cikk.
- Az ablakot újra használjuk; több kattintás nem hoz létre egymásra halmozott tudástárablakokat.

## Tartalom

1. **LEFT JOIN:** három ügyfél, két rendelés; szűrés nélkül, WHERE-ben és ON-ban megadott feltétellel. A példák megmutatják a tényleges eredménysorokat és a NULL értékeket.
2. **Időbélyeges BETWEEN:** a zárónap kinagyított idővonala és három mintapont; dátumos felső határ versus következő nap előtti kizáró határ. Az ábra feliratai a színek nélkül is értelmezhetők.
3. **Sorbecslés:** közös skálájú becsült/tényleges sávok; alulbecslés, közel pontos becslés és LIMIT miatti korai leállás. Ezek jelölt szemléltető tervadatok, nem időmérések vagy garantált optimalizálási eredmények.

Minden cikk tartalmaz rövid magyarázatot, kockázati jelölést, váltogatható példákat, korlátokat, a program felismerési feltételeit és forrásokat. Az SQL kijelölhető és másolható; sem a megnyitás, sem a példa váltása nem hajt végre SQL-t. A forráslinkeket csak felhasználói kattintás nyitja meg a böngészőben.

## Bővíthetőség

A tartalom a Core projekt `Knowledge/Content/*.json` fájljaiban található, beágyazott erőforrásként. Új cikk a meglévő táblás, idővonalas vagy becslési megjelenítéssel új tartalomfájlból felvehető; a `RuleIds` lista adja a találati kapcsolatokat. Új ábratípushoz külön megjelenítési támogatás szükséges.

A katalógus ellenőrzi az egyedi cikk- és szabályazonosítókat, a példák meglétét, a táblák oszlopszámát, a véges ábraértékeket és a HTTPS-forrásokat. A szócikkeket nem tölti le hálózatról.

## Ellenőrzések

- Katalógus, keresés, ékezetek, több keresőszó, SQL-szintaxis, találati hivatkozások.
- Valódi PostgreSQL-teszt: a két SQL-cikk összes példájának eredménye egyezik a megjelenített sorokkal (sorrendtől függetlenül).
- Windows WPF-teszt: valamennyi cikk és példa megjelenítése, keresés, szűrés, újranyitás és szűkebb ablakméret.
- GitHub Actions Windows-artefaktum: három renderelt PNG a `knowledge` könyvtárban, a teszteredmények mellett.
