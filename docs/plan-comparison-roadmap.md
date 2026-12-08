# Tervösszehasonlítás – további fejlesztések

## Már elkészült

- A tervek alól eltűnt az oldalsó magyarázatot ismétlő szövegsáv.
- Két belső fül maradt: a két terv és a változások. A kiválasztott művelet rövid magyarázata a tervek alatt nyitható le.
- A változáskártyák külön megmutatják a várható előnyt. A Seq Scan → Bitmap Heap Scan példánál ez az index alapján kijelölt adatlapok olvasása a teljes tábla átnézése helyett.
- A sorszámokból eltűntek a felesleges tizedesnullák; a tört átlagértékek megmaradnak.

## Következő témák

1. A megváltozott részekre igazított közös nézet, összekapcsolható nagyítással és görgetéssel.
2. Kattintható „Miért lett gyorsabb?” összefoglaló: átírás → más feltétel → megváltozott tervművelet. Csak az adott tervből igazolható kapcsolatot jelölje.
3. Nagy tervekben alapból a változások környéke látszódjon, a változatlan ágak összecsukva.
4. Rövid, feladathoz kapcsolódó kártyafeliratok az operátornevek mellé, például „Csak a találatok adatlapjait olvassa”.

Ezek a következő felületi tesztelés után tovább pontosíthatók.

A bitmap olvasás magyarázatának szakmai forrása: [PostgreSQL – Using EXPLAIN](https://www.postgresql.org/docs/current/using-explain.html).
