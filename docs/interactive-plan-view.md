# Interaktív terv – első kipróbálható változat

Az Elemzési összegzés ablakban az **Interaktív terv…** gomb nyitja meg. Fájlból betöltött és adatbázisból lekért tervvel is használható; nem indít új lekérdezést.

- Bal oldalon a kiválasztott SQL-utasítás eredeti szövege látszik, ha a forrás és a szövegtartomány rendelkezésre áll.
- Középen a tényleges tervfa szerepel. A nyilak a gyermekből a szülő felé továbbított sorokat jelölik, nem időbeli végrehajtási sorrendet.
- Kattintásra magyar műveletmagyarázat, becsült/mért adatok, tervtalálatok és meglévő SQL–terv összerendelések jelennek meg.
- A +/- és az ablakhoz igazítás a nagyítást kezeli, a görgetősávokkal bejárható a nagy terv. A panelek szélessége húzással módosítható.
- Az ágak összecsukhatók és újranyithatók; ez nem módosítja a tervet.

Az idő per végrehajtás átlag, a gyermekeket is tartalmazza. Nem számítunk kizárólagos időt vagy szülő–gyerek összeadást; a párhuzamos munkavégzéshez sem gyártunk falióra-részesedést. A hiányzó adatok „nincs adat” feliratot kapnak, a nulla ismétlés külön jelzés.

Ez az első nézet még nem tartalmaz SQL-részlet automatikus kiemelést, eredeti–javasolt grafikus összehasonlítást, képexportot vagy egérrel húzható vásznat. A már összerendelt SQL-megfigyelést a részleteknél mutatja. A hagyományos nézet és PDF-export változatlanul elérhető.

Kézi próba Windows alatt: nyisd meg a `examples/evidence-rules/03-correlated-subquery` SQL/JSON párt, készíts elemzést, nyisd meg az interaktív tervet. Válaszd az Aggregate, majd az events Seq Scan műveletet; ellenőrizd a magyarázatot és a kapcsolódó találatokat. Próbáld ki az össze- és kinyitást, nagyítást, keskeny ablakot, valamint egy ANALYZE-adatok nélküli tervet is.
