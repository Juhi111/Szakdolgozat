# Gyors optimalizálás – SQL-javaslatok

Ezen az ágon az alkalmazás induláskor az `OptimizationPreviewWindow` ablakot nyitja meg.
A **Gyors optimalizálás** fülön SQL-t lehet beilleszteni vagy fájlból betölteni,
és beállítható az adatbázis-kapcsolat. Az elemzés egyetlen SELECT utasításhoz
készít átírási javaslatokat a meglévő szabályokkal.

A sikeres elemzés az **Eredmények** fülre vált. Itt a tényleges `RewriteSuggestions`
lista minden eleme külön kártyán látható: cím, javasolt SQL, magyarázat,
alkalmazási feltételek és lenyitható eredeti SQL. Az SQL-szövegek kijelölhetők
és másolhatók. A javaslat nélküli elemzés külön állapotüzenetet ad.

Az SQL módosítása vagy új elemzés indítása törli a korábbi javaslatokat.
A szerkesztés közben befejeződő régi elemzés nem tölti vissza az elavult eredményt.
Hibás, üres, több utasításból álló vagy nem SELECT bemenetnél az állapotüzenet
a bemeneti fülön jelzi a teendőt.

Az eredményazonosság ellenőrzése és a futásidőmérés még nincs bekötve;
a képernyő nem mutat minta-futásidőket vagy igazolt gyorsulást. A tárolt eljárások
keresése és a mérési beállítások szintén későbbi lépések.

A korábbi `MainWindow` és a meglévő munkafolyamat megmaradt.
Visszaállításához az `App.xaml` `StartupUri` értéke `MainWindow.xaml` legyen.
A színek és stílusok az előnézeti ablakra korlátozódnak. A fülek külső görgethető
tartalmat használnak; külön görgetés csak a hosszú SQL-szövegeknél jelenik meg.

## Ellenőrzés

1. Állíts be egy kapcsolatot, majd elemezd: `SELECT customer_id FROM orders WHERE customer_id IN (42);`.
2. Az ablak váltson az Eredmények fülre, és jelenjen meg a `customer_id = 42` feltételt tartalmazó javaslat.
3. Nyisd le az eredeti SQL-t; a magyarázat és az alkalmazási feltételek is a tényleges javaslathoz tartozzanak.
4. Visszalépve szerkeszd az SQL-t. A korábbi kártya azonnal tűnjön el.
5. A `SELECT 1;` elemzése javaslat nélküli állapotot, a `SELECT FROM;` hibajelzést adjon.

A `SqlPlanVisualizer.Desktop.Tests` projekt `QuickOptimizationTests` tesztjei
a változásértesítést, a fülváltást, a hibás és javaslat nélküli bemenetet,
az elavult eredmények eldobását és a valódi WPF-kártyák megjelenését ellenőrzik Windowson.
