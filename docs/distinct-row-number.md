# DISTINCT helyett CTE és ROW_NUMBER

Az elemzés SQL-javaslatai között külön **Mérhető alternatíva** jelenik meg.
Nem része az automatikusan összevont optimalizálási lépéseknek, és nem válik
észrevétlenül a kísérleti módosítások alapjává. Az eredeti DISTINCT, az esetleges
automatikus javaslat és ez az alternatíva külön összehasonlítható.

Példa a saját tesztadatbázison:

```sql
SELECT DISTINCT c.city
FROM szakdoga_lab.customers AS c;
```

A CTE a kiválasztott oszlopok összes értéke alapján particionál, sorszámoz,
majd a külső SELECT a sorszám = 1 feltétellel tart meg egy sort csoportonként.
Megmarad az oszlopok sorrendje és neve; a technikai sorszám nem része a kimenetnek.
A NULL-értékű ismétlődéseket is összevonja. A sorszámozáshoz nem kell rendezési
szempont, mert a csoport minden sora azonos kimeneti értékeket képvisel.
Ez nem az „ügyfelenként legutóbbi rendelés” feladat: ilyen üzleti döntést nem hoz.

## Első verzió korlátai

- Egyetlen, legkülső SELECT, közönséges DISTINCT.
- Egy sémával és táblamásodnévvel megadott közvetlen tábla.
- Kizárólag másodnévvel minősített, közvetlen oszlophivatkozások a kimenetben.
- A meglévő kapcsolati szabályok metaadatellenőrzése: ismert, támogatott
  beépített oszloptípusok; nincs domain, öröklődés, partíciós tábla vagy RLS.
- Nincs DISTINCT ON, csillag, JOIN, CTE, halmazművelet, csoportosítás,
  ablakklauzula, ORDER BY, LIMIT/OFFSET vagy zárolás.
- Függvényhívást, SQL-értékfüggvényt és alkérdést tartalmazó SQL nem támogatott.
- Offline, igazolt táblaadatok nélkül nem ajánljuk fel.

A feltételeket futtatás előtt friss katalógusadatokkal újra ellenőrizzük.
Az **Ellenőrzés és ismételt mérés** a meglévő eredményellenőrzést és futásidő-
összehasonlítást használja. Az alternatíva lehet lassabb: a WindowAgg és a
rendezés költsége miatt gyorsulást előre nem állítunk.

## Tesztelés

A strukturális tesztek a teljes partíciókulcsot, a szűrés és oszlopnevek
megőrzését, az ismételt átírás kizárását, a külön alternatíva megjelenítését
és a friss metaadat-ellenőrzést fedik le. A Windowsos viewmodel-teszt azt is
ellenőrzi, hogy az alternatíva nem válik a kísérleti változat alapjává.

A CI PostgreSQL 16 konténerben is futtatja a célzott integrációs tesztet:
EXCEPT ALL mindkét irányban, NULL-ok, ismétlődések, üres eredmény, azonos és
idézőjeles aliasok, valamint a kimeneti oszlopnevek összehasonlítása.
A fixture saját, tranzakcióval visszagörgetett sémát használ.
