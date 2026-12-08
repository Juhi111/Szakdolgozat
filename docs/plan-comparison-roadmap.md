# Tervösszehasonlítás – további fejlesztések

## Már elkészült

- A tervek alól eltűnt az oldalsó magyarázatot ismétlő szövegsáv.
- Két belső fül maradt: a két terv és a változások. A kijelölt művelet rövid, önálló ismertetője a tervek alatt jelenik meg. A kattintás nem próbál csomópontot párosítani a másik tervből.
- A változáskártyák külön megmutatják a várható előnyt. A Seq Scan → Bitmap Heap Scan példánál ez az index alapján kijelölt adatlapok olvasása a teljes tábla átnézése helyett.
- A node saját megfigyelései és SQL-kapcsolatai az összehasonlító nézetben is megjelennek. Üres javaslatblokk helyett a műveletfajta általános útmutatója látszik.
- A sorszámsegítség helyben magyarázza a kijelölt művelet adatait; a bitmap lépések eltérő jelentését is kezeli.
- A sorszámokból eltűntek a felesleges tizedesnullák; a tört átlagértékek megmaradnak.

## Következő témák

1. A megváltozott részekre igazított közös nézet, összekapcsolható nagyítással és görgetéssel.
2. Kattintható „Miért lett gyorsabb?” összefoglaló: átírás → más feltétel → megváltozott tervművelet. Csak az adott tervből igazolható kapcsolatot jelölje.
3. Nagy tervekben alapból a változások környéke látszódjon, a változatlan ágak összecsukva.
4. Rövid, feladathoz kapcsolódó kártyafeliratok az operátornevek mellé, például „Csak a találatok adatlapjait olvassa”.

Ezek a következő felületi tesztelés után tovább pontosíthatók.

A bitmap olvasás magyarázatának szakmai forrása: [PostgreSQL – Using EXPLAIN](https://www.postgresql.org/docs/current/using-explain.html).
