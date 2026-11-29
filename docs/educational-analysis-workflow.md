# Érthető elemzés és választható kísérleti átírások

Az új főablakban balra az SQL, jobbra az utasításválasztó és az SQL-/tervmegfigyelések vannak. Az üzenetnapló alul átméretezhető. A fájlos párosítás az adatbázisos módokban rejtett.

## Elemzés és szemléltetés

- EXPLAIN JSON önmagában is elemezhető: fájlos mód, betöltés, Elemzés indítása. Nincs hozzá kitalált SQL-párosítás vagy adatbázis-futtatás. Több terv esetén válassz tervet a jobb oldali párosítási részen.
- A becsült tervben a hiányzó mért értékek nem nullák. A futásidő összehasonlításához mérés kell.
- Az összegzés elkülöníti az SQL mintáit és az önálló tervmegfigyeléseket. Az összerendelt bizonyíték csak egyszer, az SQL-megfigyelés alatt szerepel.
- A megállapításokból kikerültek az AST-útvonalak; a strukturált forráspozíciók és bizonyítékazonosítók megmaradtak. A csomóponton „tervmegfigyelés” szerepel, SQL-kapcsolatot csak létező összerendelésnél mutatunk.
- A javaslatablak külön fülei: SQL-javaslatok, Mérési eredmények, Mi változott a végrehajtásban? Az utóbbi két nagyobb fát és kiválasztható műveletcsoportokat mutat. A kiválasztott csoport arany keretet kap mindkét fában; nem állítunk egyenkénti csomópont-megfelelést.
- Legfeljebb öt csoport kiemelt. Jelölt a megváltozott darabszámú csoport, a találatot tartalmazó csoport vagy a legnagyobb idő×ismétlésszám legalább 5%-át elérő csoport. A rendezés a szerkezeti változást, majd a nagyságrendet követi. Ez heurisztikus figyelemirányítás, nem futásidő-részesedés vagy okozati nyereség. Minden további csoport lenyithatóan elérhető.

## Kísérleti SQL-változat

A jelölőnégyzetek alapból nincsenek kiválasztva. A szürke opcióhoz nincs támogatott alak. A készítés nem indít SQL-t; a formázott előnézet külön javaslatként bekerül a listába és a mérési választóba. Az eredeti és az automatikus változat megmarad.

Támogatott, kifejezetten eredménymódosító próbák:

1. A legkülső közönséges DISTINCT elhagyása (DISTINCT ON kizárva): duplikátumok jelenhetnek meg.
2. LOWER/UPPER eltávolítása egyszerű WHERE/ON összehasonlítás bal oldaláról, közvetlen oszlophivatkozásnál: kis-/nagybetűs jelentés megváltozhat. Saját sémabeli függvényhez, összetett függvényhez nem nyúlunk.
3. Kezdő százalékjelek eltávolítása egyszerű pozitív LIKE literálból: részszöveg helyett kezdőszöveg. Escape-et tartalmazó, explicit ESCAPE-es, ILIKE/NOT LIKE, csak százalékjelekből álló mintát nem írunk át.
4. Egyetlen * vagy tábla.* kimeneti elem cseréje megadott oszlopnevekre: csak oszlophivatkozásokat fogadunk el. A kimeneti szerkezet és DISTINCT mellett a sorok száma is változhat.

A kiindulás az automatikus javaslat, ha van; különben az eredeti SQL. Minden bejelölt opció támogatott előfordulásait módosítjuk. Ha bármely választás nem alkalmazható, nem készül részleges változat. AST-módosítást és újraparszolást használunk. Nem általános szöveges javaslat-végrehajtó: indexlétrehozás, tetszőleges JOIN-átalakítás és kitalált rendezés nem történik.

Futtatás előtt külön figyelmeztetés jelenik meg. A preflight újragenerálja a kísérleti SQL-t, és az automatikus alapváltozat metaadatfeltételeit is ellenőrzi. A meglévő egy-SELECT validátor, csak olvasható tranzakció és időkorlát továbbra is érvényes. Eltérő eredménynél a szöveg „Az eredmény megváltozott”; a teljesítmény nem minősíti helyesnek a szemantikát. Oszlopszerkezet-eltérés külön eredménykülönbség, nem elhallgatott egyezés. Az ismételt teljes összehasonlítás elérhető; a kísérleti választások egyenkénti mérése ebben a csomagban nincs bekötve az automatikus lépésláncba.

## Kézi ellenőrzés

- Csak becsült JSON betöltése kapcsolat és SQL nélkül: összegzés és terv megnyílik, nincs kitalált mért idő vagy SQL-javaslat.
- SQL + fájlos terv: megerősítendő párosítás; adatbázisos mód: automatikus hozzárendelés.
- Összetett SQL-nél kísérleti checkboxok bekapcsolása, oszloplista megadása, előnézet készítése; létrehozáskor nincs futtatás.
- Változat kiválasztása, becsült terv vagy ismételt mérés: figyelmeztetés után fut; eltérő eredmény külön jelölve.
- Tervváltozás fül: csoport kiválasztása kiemeli a fákat; további műveletek nem vesznek el.
