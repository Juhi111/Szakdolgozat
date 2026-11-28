# Eredményellenőrzés és ismételt teljesítménymérés

## Felületi használat

1. Tölts be SQL-t, válassz kapcsolatot és kérj hozzá tervet az adatbázisos elemzéssel.
2. Az összegzésből nyisd meg az **SQL-javaslatok és összehasonlítás** ablakot.
3. Válassz javaslatot. A **Becsült terv lekérése** továbbra sem indít eredményellenőrzést vagy ismételt mérést.
4. Az **Ellenőrzés és ismételt mérés** ténylegesen futtatja mindkét SQL-t. A megerősítő ablak ezt külön jelzi.
5. Az eredmény tartalmazza a soregyezés állapotát, az öt mérési pár mediánját, minimumát és maximumát. A mérési körülmények alatt az egyedi minták és a futtatási sorrend is megnyitható. Ezek a teljes összehasonlítás PDF-exportjába is bekerülnek.

## Mit ellenőrzünk?

Először az oszlopok számát, neveit és PostgreSQL típusazonosítóit ellenőrizzük. Ezután mindkét teljes eredményt MATERIALIZED CTE-ben értékeljük ki, és kétirányú EXCEPT ALL különbséget keresünk. Nem csak sorszámot, nem mintát és nem hashértéket hasonlítunk: a duplikációk darabszáma és a NULL-ok is számítanak. Az eredménysorok nem kerülnek az alkalmazásba vagy a naplóba; csak az állapot és a darabszámok.

Az állapot: **egyező sorok**, **eltérő eredmény**, vagy **nem eldönthető**. Például a JSON típushoz hiányzó egyenlőségi operátor vagy az ellenőrzés szerveroldali időkorlátja nem jelent egyezést. Ilyenkor a mérés folytatható, de az ellenőrzés sikertelensége megmarad a jelentésben. Más adatbázishiba megszakítja a folyamatot.

Az egyezés az adott adatpillanatban, a PostgreSQL összehasonlítási szabályai szerint igazolt **sorhalmaz-egyezés ismétlődésekkel**. Nem bizonyít minden lehetséges adatra szemantikai azonosságot, és nem ellenőrzi a sorok sorrendjét. Az ORDER BY nélküli LIMIT, a random(), az időfüggő vagy külső állapottól függő függvények okozhatnak eltérést. Két üres eredmény egyezése sem általános bizonyíték. Eltérő vagy nem eldönthető eredménynél a futásidőadatok nem minősítik helyesnek az átírást.

## Hogyan mérünk?

Az eredményellenőrzés és a mérések egyetlen kapcsolaton, REPEATABLE READ, READ ONLY tranzakcióban történnek. Egy bemelegítő pár után öt teljes mérési pár következik: eredeti–javasolt, javasolt–eredeti, majd felváltva. A PostgreSQL EXPLAIN ANALYZE `Execution Time` értékét használjuk; a bemelegítés és az eredményellenőrzés ideje nem számít bele. A felület és a PDF a mediánt, minimumot, maximumot, mintaszámot és az egyedi mintákat mutatja.

Az eredeti SQL is frissen fut: az összehasonlítás nem a régi terv idejét használja. A két tervfa a saját mediánjához legközelebbi, ténylegesen mért tervet mutatja. A korábbi elemzés objektuma változatlan marad; az új eredeti terv találatait újra kiszámítjuk.

Műveletenként 10 másodperces szerveroldali időkorlát, 3 másodperces zárolási időkorlát és a teljes sorozatra 3 perces megszakítás van. Megszakítás vagy hibás/hiányos mérési pár esetén nem készül részleges sikerjelentés. A tranzakció a végén visszagörgetődik. A READ ONLY nem teszi ártalmatlanná a külső mellékhatású függvényeket; továbbra is szűk jogosultságú kapcsolatot használj (lásd database-access.md).

A mérés bemelegített környezetet mutat. Nem üríti a szerver gyorsítótárát, nem izolálja más felhasználók terhelését, és nem garantál éles környezetben tartós gyorsulást. A teljes eredményellenőrzés nagy eredménynél szerveroldali memóriát és ideiglenes lemezterületet is használhat.

## Ellenőrzés fejlesztőknek

A `RewriteExecutionTests` külön vizsgálja a mediánt és a hiányos minták elutasítását. A `SQLPLAN_METADATA_TEST_CONNECTION` megadásával élő PostgreSQL-en futnak a duplikált/NULL/üres eredmények, eltérő tartalom és típus, nem támogatott JSON-egyenlőség, CTE, azonos oszlopnevek, READ ONLY / REPEATABLE READ és megszakítás tesztjei. A Desktop-tesztek ellenőrzik a friss alapvonal és az eredményállapot megjelenítését, a PDF-tesztek az új mezőket tartalmazó export elkészítését.

PostgreSQL háttér: https://www.postgresql.org/docs/18/queries-union.html és https://www.postgresql.org/docs/18/transaction-iso.html
