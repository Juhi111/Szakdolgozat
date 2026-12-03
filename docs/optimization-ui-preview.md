# Gyors optimalizálás – SQL-javaslatok

Ezen az ágon az alkalmazás induláskor az `OptimizationPreviewWindow` ablakot nyitja meg.
A **Gyors optimalizálás** fülön SQL-t lehet beilleszteni vagy fájlból betölteni,
és beállítható az adatbázis-kapcsolat. Az elemzés egyetlen SELECT utasításhoz
készít átírási javaslatokat a meglévő szabályokkal.

A sikeres elemzés az **Eredmények** fülre vált. Itt minden tényleges javaslat
külön kártyán látható: cím, javasolt SQL, mérési gombok és rövid eredmény.
Az **Eredmények** melletti **Részletek** fül ugyanazokhoz a változatokhoz mutatja
a változások magyarázatát, az alkalmazási feltételeket, az eredeti SQL-t és
az ellenőrzés és mérés körülményeit. A javasolt SQL tagoltan, behúzásokkal jelenik meg; a formázás nem módosítja a futtatott SQL-t. Az SQL-szövegek kijelölhetők és másolhatók. A javaslat nélküli elemzés külön állapotüzenetet ad.

Az SQL módosítása vagy új elemzés indítása törli a korábbi javaslatokat.
A szerkesztés közben befejeződő régi elemzés nem tölti vissza az elavult eredményt.
Hibás, üres, több utasításból álló vagy nem SELECT bemenetnél az állapotüzenet
a bemeneti fülön jelzi a teendőt.

A kártyák **Ellenőrzés és mérés** gombja a kiválasztott adatbázison futtatja
az eredeti és a javasolt SQL-t. Először az eredeti becsült tervet kéri le,
majd a meglévő összehasonlító szolgáltatással ellenőrzi az átírás feltételeit,
az eredményegyezést és a futásidőt. Sikertelen előfeltételnél a mérés nem indul el.

A **Mérési beállítások** alatt választható gyors próba (3 pár); alapból 5 pár
fut. Az eredményellenőrzés és egy bemelegítő pár után a futtatás sorrendje
váltakozik. Az összehasonlítás közös REPEATABLE READ adatpillanatban, csak
olvasható tranzakcióban történik. A teljes művelet időkorlátja 3 perc.
A **Megszakítás** gomb leállítja az aktuális műveletet. Egyszerre egy kártya
mérhető; közben új elemzés sem indítható.

Minden kártya saját eredményt tart meg: ellenőrzési állapot, két medián
futásidő, százalékos időváltozás és egymondatos összefoglaló. A részletes teljesítményértékelés a Részletek fülön olvasható. Az eltérő, üres vagy
bizonytalan eredmény külön jelzést kap. A részletek között az előfeltételek
ellenőrzése, a mérési módszer és a forráskapcsolat is olvasható.
A sorok sorrendjét az eredményellenőrzés nem vizsgálja.

SQL-szerkesztés, kapcsolatváltás és ablakbezárás megszakítja az aktuális mérést;
későn visszaérkező adat vagy folyamatjelzés nem írhatja felül az új állapotot.
Kapcsolatváltáskor minden korábbi mérés érvényét veszti; a kapcsolatablak
változtatás nélküli bezárása megtartja az eredményeket. A tárolt eljárások keresése a bemeneti fülön érhető el.

A korábbi `MainWindow` és a meglévő munkafolyamat megmaradt.
Visszaállításához az `App.xaml` `StartupUri` értéke `MainWindow.xaml` legyen.
A színek és stílusok az előnézeti ablakra korlátozódnak. A fülek külső görgethető
tartalmat használnak; külön görgetés csak a hosszú SQL-szövegeknél jelenik meg.

## Ellenőrzés

1. Állíts be egy kapcsolatot, majd elemezd: `SELECT customer_id FROM orders WHERE customer_id IN (42);`.
2. Az ablak váltson az Eredmények fülre, és jelenjen meg a `customer_id = 42` feltételt tartalmazó javaslat.
3. Válts a Részletek fülre: az eredeti SQL, a magyarázat és az alkalmazási feltételek a megfelelő javaslathoz tartozzanak. Mérés után itt jelenjenek meg az ellenőrzés és mérés körülményei is.
4. A kártyán indítsd az Ellenőrzés és mérés műveletet. Látszódjon a folyamatjelzés, majd az eredményellenőrzés és a medián futásidők.
5. Próbáld ki a 3 páros gyors mérést és a megszakítást; megszakítás után újra lehessen indítani.
6. Válts kapcsolatot: a kártya maradjon meg, a korábbi mérés tűnjön el. Változtatás nélküli kapcsolatablak-bezáráskor maradjon meg.
7. Visszalépve szerkeszd az SQL-t. A korábbi kártya azonnal tűnjön el, futó mérés esetén is.
8. A `SELECT 1;` elemzése javaslat nélküli állapotot, a `SELECT FROM;` hibajelzést adjon.

A `SqlPlanVisualizer.Desktop.Tests` projekt `QuickOptimizationTests` tesztjei
a változásértesítést, a fülváltást, a hibás és javaslat nélküli bemenetet,
az elavult eredmények eldobását, a mérési állapotváltásokat és a valódi WPF-kártyák
gombjait, folyamatjelzését, mérési eredményét ellenőrzik Windowson.
A `QuickOptimizationRewriteMeasurementTests` a szolgáltatások összekötését,
a kapcsolat pillanatképét, az előfeltételeket és a megszakítást ellenőrzi;
PostgreSQL-kapcsolat megadásával egy generált javaslat teljes mérési folyamata is lefut.

## Kapcsolatablak

A kapcsolatablak a gyors optimalizálás színeit használja, szélessége 520 képpont,
magassága a tartalomhoz igazodik. Mentett kapcsolat esetén a profilválasztó és
jelszómező alatt a Kapcsolat használata, Tesztelés gombok és a státusz látható.
A kapcsolati adatok és a profilkezelés lenyitható; profil nélküli első indításkor
a szerkesztő automatikusan megnyílik. Profilváltáskor a jelszó törlődik.
A szerkesztő külön görgethető, így a kapcsolati műveletek könnyen elérhetők maradnak.

## Függvények és tárolt eljárások

A Tárolt eljárás keresése fül a kiválasztott kapcsolat adatbázisában keres.
A névrészlet nem érzékeny a kis- és nagybetűkre; a séma pontos, opcionális szűrő.
Üres névvel is kereshető, legfeljebb 200 találat jelenik meg; a csonkolást üzenet jelzi.
A keresőszöveg SQL-paraméter, a százalékjel és aláhúzás is szó szerinti karakter.
A rendszersémákat, aggregátumokat és ablakfüggvényeket nem listázzuk.

A találatok sémát, nevet, típust és azonosító paraméterlistát mutatnak.
Kiválasztáskor az OID és a szignatúra alapján lekérjük a CREATE OR REPLACE definíciót.
A kód kijelölhető és másolható; a függvényt/eljárást nem futtatjuk.
Az egyetlen SELECT-et tartalmazó SQL-nyelvű függvényekhez paramétermezők jelennek meg.
Adj meg SQL-konstansokat (például `42`, `'2025-01-01'`, `NULL`), majd használd az
SQL-javaslatok készítése gombot. Az alkalmazás a törzs SELECT-jét az AST-ben behelyettesített,
a deklarált típusra konvertált értékekkel tölti az SQL mezőbe, és elindítja az elemzést.
A teljes definíciót és a függvényt nem futtatja. A SELECT paraméternevű, egytagú
hivatkozásait és a `$1` jellegű hivatkozásokat paraméterként értelmezi; az oszlopokat
érdemes táblanévvel/aliasszal minősíteni a törzsben.
PL/pgSQL, eljárások, több utasítás/lekérdezési szint, saját munkamenet-beállítás és
nem támogatott paramétertípus esetén egyértelmű üzenet kéri a SELECT kézi előkészítését.

Új keresési feltétel, kapcsolatváltás, megszakítás vagy ablakbezárás érvényteleníti
az aktuális lekérést. Későn visszaérkező eredmény nem jelenhet meg másik kapcsolatnál
vagy másik kijelölt rutin mellett. A lekérés időkorlátja 30 másodperc.
