# Kézi tesztcsomag — 60 SQL-példa

A [complex](complex/README.md) könyvtárban további **8 hosszabb, több átírást kombináló lekérdezés** található, ugyanazokhoz a mintaadatokhoz.

## Indulás

1. Külön tesztadatbázisban futtasd a `00-setup.sql` fájlt pgAdmin vagy psql segítségével. A program elemzési ablakába ne a telepítőszkriptet töltsd! A szkript saját `spv_playground` sémát készít, meglévőt nem ír felül; a táblákban 500 ügyfél, 12 004 rendelés és 1000 esemény lesz.
2. A programban válaszd ezt az adatbázist, a séma legyen `spv_playground`. Neon esetén maradjon a teljes tanúsítvány-ellenőrzéses TLS. A tesztcsomag nem tartalmaz jelszót.
3. Nyiss meg egy fájlt a `queries` könyvtárból, vagy a `01-all-queries.sql` fájlt az SQL-választó kipróbálásához. Az elemzés mindig a kiválasztott utasításra vonatkozzon.
4. Az átírásokhoz használd az adatbázisos módot: több szabálynak típus- és kulcsmetaadat kell. Nézd meg az egyedi és az összevont javaslatot, majd az eredményellenőrzést és az ismételt mérést. A DISTINCT → ROW_NUMBER külön alternatíva, nem garantált gyorsítás.
5. A védőkorlátos példáknál az a jó eredmény, ha a megnevezett veszélyes csere NEM jelenik meg. Más, alkalmazható javaslat ettől még megjelenhet.

## Offline és csak becsült terv

pgAdminban futtasd például:

```sql
EXPLAIN (ANALYZE, BUFFERS, VERBOSE, FORMAT JSON)
SELECT DISTINCT city FROM spv_playground.customers ORDER BY city;
```

A teljes JSON-értéket mentsd `.json` fájlba, és offline módban párosítsd ugyanazzal az SQL-lel. Csak becsléshez hagyd el az ANALYZE és BUFFERS opciókat. Ilyenkor ne jelenjen meg mért futásidő vagy tényleges sorszám. Az offline mód nem futtatja a lekérdezést.

## Mire ne számíts automatikusan?

A terv a PostgreSQL-verziótól, statisztikától és erőforrásoktól függ. A példák nem garantálnak JIT-et, párhuzamosítást vagy lemezre írást. A két eredmény egyezése ezen az adathalmazon nem általános matematikai bizonyítás. Az oktatási példák egy része a jelentésbeli különbséget mutatja, nem feltétlenül külön felismerési szabályt.

A csomag nem módosít szerverbeállítást. Ha végleg törölnéd a tesztadatokat, külön, kézzel futtathatod: `DROP SCHEMA spv_playground CASCADE;` — ez a séma minden objektumát törli.

## Példák és elvárt megfigyelések

| Fájl | Téma | Mit figyelj? |
|---|---|---|
| [queries/01.sql](queries/01.sql) | Összeadás a feltételben (Átírás / megfigyelés) | A konstans áthelyezhető; az eredménysorok egyezzenek. |
| [queries/02.sql](queries/02.sql) | Kivonás és OR (Átírás / megfigyelés) | Mindkét ágban kereshető aritmetikai átírás. |
| [queries/03.sql](queries/03.sql) | Dátumra alakítás (Átírás / megfigyelés) | Félig nyitott napi tartomány; az esti sor is maradjon meg. |
| [queries/04.sql](queries/04.sql) | Dátum kizárása (Átírás / megfigyelés) | A kizárt nap két oldalán lévő tartomány; NULL továbbra sem találat. |
| [queries/05.sql](queries/05.sql) | Év kinyerése (Átírás / megfigyelés) | Éves tartományra írható, típusalapú ellenőrzéssel. |
| [queries/06.sql](queries/06.sql) | Hónap eleje (Átírás / megfigyelés) | Januári tartomány, nem minden év januárja. |
| [queries/07.sql](queries/07.sql) | Negyedév (Átírás / megfigyelés) | Illeszkedő negyedévhatár. |
| [queries/08.sql](queries/08.sql) | Hét (Átírás / megfigyelés) | Hétfői hétkezdet. |
| [queries/09.sql](queries/09.sql) | Egyelemű IN (Átírás / megfigyelés) | Egyszerű egyenlőség. |
| [queries/10.sql](queries/10.sql) | Ismételt IN-elemek (Átírás / megfigyelés) | Duplikált konstansok kiszűrése. |
| [queries/11.sql](queries/11.sql) | OR azonos oszlopon (Átírás / megfigyelés) | IN-lista lehet belőle. |
| [queries/12.sql](queries/12.sql) | LIKE helyettesítő nélkül (Átírás / megfigyelés) | Típus és kolláció mellett egyenlőségre egyszerűsíthető. |
| [queries/13.sql](queries/13.sql) | Logikai CASE (Átírás / megfigyelés) | IS TRUE; a NULL ág ne változzon. |
| [queries/14.sql](queries/14.sql) | Fordított CASE (Átírás / megfigyelés) | IS NOT TRUE; a NULL sorok is találatok. |
| [queries/15.sql](queries/15.sql) | COUNT helyett létezés (Átírás / megfigyelés) | EXISTS lehetőség; a darabszám nem része a kimenetnek. |
| [queries/16.sql](queries/16.sql) | Hiány vizsgálata COUNT-tal (Átírás / megfigyelés) | NOT EXISTS lehetőség. |
| [queries/17.sql](queries/17.sql) | HAVING csoportkulcson (Átírás / megfigyelés) | Csak a csoportkulcs feltétele kerülhet WHERE-be. |
| [queries/18.sql](queries/18.sql) | DISTINCT elsődleges kulcson (Átírás / megfigyelés) | Metaadat alapján felesleges DISTINCT; külön ROW_NUMBER-alternatíva is lehet. |
| [queries/19.sql](queries/19.sql) | DISTINCT JOIN után (Átírás / megfigyelés) | EXISTS vizsgálata kulcsbizonyítékkal; külön rangsorolós alternatíva. |
| [queries/20.sql](queries/20.sql) | Bal oldali összekapcsolásból hiány (Átírás / megfigyelés) | NOT EXISTS, a bal oldali feltétel megmarad. |
| [queries/21.sql](queries/21.sql) | NOT IN nem NULL kulcsokkal (Átírás / megfigyelés) | NOT NULL metaadatok alapján NOT EXISTS lehetséges. |
| [queries/22.sql](queries/22.sql) | DISTINCT ismétlődő értékekkel (Átírás / megfigyelés) | ROW_NUMBER alternatíva: NULL egyszer szerepel. |
| [queries/23.sql](queries/23.sql) | DISTINCT kifejezéssel (Átírás / megfigyelés) | A kifejezés eredményén történjen az egyedivé tétel. |
| [queries/24.sql](queries/24.sql) | DISTINCT CTE-ből (Átírás / megfigyelés) | Meglévő CTE megőrzése. |
| [queries/25.sql](queries/25.sql) | DISTINCT alkérdésből (Átírás / megfigyelés) | Az UNION ALL és a külső DISTINCT külön szerepet kap. |
| [queries/26.sql](queries/26.sql) | DISTINCT csoportosítással (Átírás / megfigyelés) | GROUP BY és HAVING megmarad. |
| [queries/27.sql](queries/27.sql) | DISTINCT lapozással (Átírás / megfigyelés) | Ugyanaz a rendezett oldalméret és oszlopnév. |
| [queries/28.sql](queries/28.sql) | DISTINCT csillaggal (Átírás / megfigyelés) | A csillag kibontásához teljes oszlopmetaadat kell. |
| [queries/29.sql](queries/29.sql) | DISTINCT ablakfüggvénnyel (Átírás / megfigyelés) | Az eredeti ablakfüggvény is megmarad. |
| [queries/30.sql](queries/30.sql) | Technikai névütközés (Átírás / megfigyelés) | Az alias ne térítse el a rendezést. |
| [queries/31.sql](queries/31.sql) | CTE-ben lévő aritmetika (Átírás / megfigyelés) | A belső SELECT is átírható. |
| [queries/32.sql](queries/32.sql) | UNION-ágak (Átírás / megfigyelés) | Mindkét SELECT-blokk felismerhető. |
| [queries/33.sql](queries/33.sql) | NOT alatti feltétel (Átírás / megfigyelés) | Az egyszerűsítés ne fordítsa meg a logikát. |
| [queries/34.sql](queries/34.sql) | Üres eredmény (Átírás / megfigyelés) | 0 sor nem bizonyít általános egyenértékűséget. |
| [queries/35.sql](queries/35.sql) | DISTINCT ON (Védőkorlát) | Nem közönséges DISTINCT; ne készüljön általános ROW_NUMBER-csere. |
| [queries/36.sql](queries/36.sql) | Változó függvény (Védőkorlát) | Ne ajánljon automatikus DISTINCT–ROW_NUMBER átírást. |
| [queries/37.sql](queries/37.sql) | Nullable NOT IN (Védőkorlát) | A belső NULL miatt az eredmény üres; nem cserélhető vakon NOT EXISTS-re. |
| [queries/38.sql](queries/38.sql) | CTE azonos nevű fizikai táblával (Védőkorlát) | A fizikai customers kulcsa itt nem bizonyít egyediséget. |
| [queries/39.sql](queries/39.sql) | Nem illeszkedő hónaphatár (Védőkorlát) | Ne alkalmazza a január elsejére szánt tartománycserét. |
| [queries/40.sql](queries/40.sql) | Időzónás oszlop (Védőkorlát) | A munkamenet időzónája számít; egyszerű timestamp-szabály ne írja át. |
| [queries/41.sql](queries/41.sql) | BETWEEN nap végén (Oktatási megfigyelés) | A 12002-es esti sor kimarad. Szándékot kell tisztázni. |
| [queries/42.sql](queries/42.sql) | Teljes január (Összehasonlító pár) | Hasonlítsd a BETWEEN példához: a 12002-es sor bekerül. |
| [queries/43.sql](queries/43.sql) | Kisbetűs keresés (Kísérleti átírás) | Kísérleti elhagyása megváltoztatja az eredményt. |
| [queries/44.sql](queries/44.sql) | Részszöveg keresés (Kísérleti átírás) | A kezdő % eltávolítása más keresést jelent. |
| [queries/45.sql](queries/45.sql) | Minden oszlop (Kísérleti átírás) | A megadott oszlopokra szűkítés kimeneti szerkezetet változtat. |
| [queries/46.sql](queries/46.sql) | DISTINCT elhagyása (Kísérleti átírás) | A kísérleti elhagyás után ismétlődő sorok várhatók. |
| [queries/47.sql](queries/47.sql) | Korreláló kimeneti alkérdés (Tervmegfigyelés) | SubPlan loops és idő, SQL–terv kapcsolat. |
| [queries/48.sql](queries/48.sql) | Index nélküli korreláció (Tervmegfigyelés) | Ismételt beolvasás és eldobott sorok; a terv választása adatfüggő. |
| [queries/49.sql](queries/49.sql) | Rendezés (Tervmegfigyelés) | Sort vagy más választott stratégia, top-N lehetőség. |
| [queries/50.sql](queries/50.sql) | Nagyobb rendezett kimenet (Tervmegfigyelés) | Hasonlítsd a LIMIT-es tervhez; kis adaton nem feltétlenül használ lemezt. |
| [queries/51.sql](queries/51.sql) | Aggregálás (Tervmegfigyelés) | Aggregate és Sort, befoglaló idők nem összeadhatók. |
| [queries/52.sql](queries/52.sql) | Materializált CTE (Tervmegfigyelés) | CTE Scan és külső szűrés, PostgreSQL 12+. |
| [queries/53.sql](queries/53.sql) | Beolvasás nagy hányadon (Negatív kontroll) | Seq Scan is lehet helyes választás; ne legyen önmagában hiba. |
| [queries/54.sql](queries/54.sql) | Részleges index feltétele (Tervmegfigyelés) | A részleges index választható; használata nem garantált. |
| [queries/55.sql](queries/55.sql) | NULL különbözőség (Összehasonlító pár) | A NULL városok kimaradnak. |
| [queries/56.sql](queries/56.sql) | NULL is különböző (Összehasonlító pár) | A NULL városok is bekerülnek; nem automatikusan egyenértékű csere. |
| [queries/57.sql](queries/57.sql) | COUNT oszlop és csillag (Oktatási megfigyelés) | COUNT(city) nem számolja a NULL-t. |
| [queries/58.sql](queries/58.sql) | LEFT JOIN utólagos szűrése (Összehasonlító pár) | A pár nélküli ügyfelek eltűnnek. |
| [queries/59.sql](queries/59.sql) | LEFT JOIN kapcsolati szűrése (Összehasonlító pár) | A pár nélküli ügyfelek megmaradnak; eltérő jelentés. |
| [queries/60.sql](queries/60.sql) | Hosszabb IN-lista (Oktatási megfigyelés) | Tervezési időt is nézd; ANY-ra cserélve nem garantált gyorsulás. |
