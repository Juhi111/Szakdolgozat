# DISTINCT helyett CTE és ROW_NUMBER

Az elemzés SQL-javaslatai között külön **Mérhető alternatíva** jelenik meg.
Nem kerül automatikusan az összevont optimalizálási lépésekbe, és nem válik
észrevétlenül a kísérleti módosítások alapjává. A meglévő eredményellenőrzéssel,
ismételt méréssel és vizuális tervösszehasonlítással vizsgálható.

## Működés

1. Az első, materializált CTE az eredeti lekérdezést tartalmazza DISTINCT,
   végső rendezés és lapozás nélkül. Megmaradnak a JOIN-ok, szűrések, korrelált
   alkérdések, GROUP BY/HAVING, ablakfüggvények és a meglévő belső CTE-k.
2. A második CTE minden kimeneti oszlop együttes értéke alapján particionál,
   és ROW_NUMBER()-ral sorszámoz.
3. A külső SELECT a sorszám = 1 feltétellel tart meg egy sort csoportonként.
   Visszaállítja az eredeti oszlopneveket, majd alkalmazza az eredeti rendezést
   és LIMIT/OFFSET vagy FETCH korlátot. A sorszám nem kerül a kimenetbe.

A kimeneti kifejezéseket nem másoljuk át a partíciókulcsba: a már kiszámított
köztes oszlopokat használjuk. Az eredeti GROUP BY aliasok jelentése megmarad,
mert a belső SELECT oszlopneveit nem nevezzük át; a CTE oszloplistája adja a
technikai neveket. Duplikált, idézőjeles vagy rn nevű kimeneti alias is működik.

A NULL-ismétlődések ugyanúgy csoportba kerülnek. Nem az „ügyfelenként legutóbbi
rendelés” feladatot oldjuk meg: ilyen üzleti döntést nem hozunk.

## Példák

```sql
SELECT DISTINCT c.city
FROM szakdoga_lab.customers c
ORDER BY c.city NULLS LAST
LIMIT 20 OFFSET 5;

SELECT DISTINCT c.city, o.sales_channel
FROM szakdoga_lab.customers c
JOIN szakdoga_lab.orders o ON o.customer_id = c.customer_id
ORDER BY c.city, o.sales_channel;

WITH cities AS (
    SELECT lower(c.city) AS city
    FROM szakdoga_lab.customers c
)
SELECT DISTINCT city FROM cities ORDER BY city;
```

A rendezés hivatkozhat kimeneti névre, sorszámra vagy a kimenetben szereplő
azonos kifejezésre. A DESC/ASC, NULLS FIRST/LAST és FETCH WITH TIES megmarad.
Teljes rendezés nélkül a kiválasztott lap és az egyenlő kulcsú sorok sorrendje
nem garantált; ez az eredeti SQL-re is igaz.

## Megmaradt korlátok és okuk

- PostgreSQL 12+ szükséges az AS MATERIALIZED szintaxishoz.
- A legkülső, közönséges SELECT DISTINCT az alternatíva célpontja.
  DISTINCT ON más feladat, az egész halmazművelet átírása pedig külön szabály.
- Az egyszerű oszlopok, függvényhívások és néhány alapművelet nevét megőrizzük.
  CASE, cast, skalár alkérdés és összetett mezőelérés esetén adj explicit AS nevet,
  hogy ne találgassuk a PostgreSQL által képzett kimeneti nevet.
- Csillagkimenetet közvetlen táblákból, teljes és oszlopsorrendet is rögzítő
  metaadatból bontunk ki. A hozzáférési jogok miatt részleges oszloplista nem elég.
  NATURAL/USING, származtatott tábla vagy CTE csillagkimenetét nem találgatjuk.
- Ismeretlen vagy változó eredményű függvények, zárolás, adatot módosító CTE,
  valamint alkérdéses LIMIT/OFFSET nem támogatott. Az utóbbi áthelyezése
  megváltoztathatná a névfeloldási környezetet.
- A beépített függvények szokásos jelentését feltételezzük. Teljesen egyéni
  operátor- és függvényrendszerre nem állítunk általános egyenértékűséget.

Explicit oszloplistánál nem kell kulcs- vagy táblatípus-metaadat az átalakításhoz,
így offline is elkészülhet. Futás előtt az SQL-ből újrageneráljuk az alternatívát.
Csillagfeloldás esetén friss katalógusadatokból is megismételjük az előállítást.

## Teljesítmény és ellenőrzés

A materializálás, WindowAgg és rendezés többletmunkát is okozhat: gyorsulást
előre nem állítunk. Az **Ellenőrzés és ismételt mérés** adja a visszajelzést.
A PostgreSQL-integrációs tesztek kétirányú EXCEPT ALL-lal ellenőrzik az értékeket
és ismétlődéseket, külön összevetik az oszlopneveket, és a rendezett/lapozott
eseteknél a sorok sorrendjét is. NULL-ok, üres eredmény, JOIN, CTE, aggregálás,
ablakfüggvény, alkérdés, névütközés és teljes metaadatból feloldott csillag szerepel.
