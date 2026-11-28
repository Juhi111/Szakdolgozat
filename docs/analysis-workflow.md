# Az elemzési folyamat felépítése

A főablak összeállítási pontja a `MainViewModelDependencies.Create`. Itt jönnek létre a fájlkezelő, elemző, előzménymentő és összegzésablak-szolgáltatások. A MainViewModel konstruktorában ezek külön is átadhatók, így tesztben nincs szükség valódi fájlválasztó ablakra vagy lemezműveletre. A korábbi konstruktor kompatibilitási belépési pontként megmaradt.

Az `IAnalysisWorkflowService` feladata az SQL feldolgozása és elemzése, az EXPLAIN JSON feldolgozása, a terv elemzése, a kiválasztott pár megállapításainak összeállítása és a metaadatokkal történő kiegészítés. Az Infrastructure-beli megvalósítás nem függ WPF-től. Az előzménymentés feltételeit és a mentendő bejegyzés előállítását az `AnalysisHistoryRecorder` kezeli.

A MainViewModel felel továbbra is a kiválasztásokért, a felületi gyűjteményekért, a folyamat indításáért és megszakításáért. A dokumentumverziók ellenőrzése megmaradt: egy közben lecserélt SQL vagy terv korábban indított műveletének eredménye nem tölthető vissza. Fájlos elemzéshez nem kell adatbázis-kapcsolat; az adatbázisos módokhoz továbbra is szükséges.

A `DatabaseServiceBoundary` a kapcsolat- és tervlekérési szolgáltatások Npgsql-hibáit `DatabaseOperationException` kivétellé alakítja. A felület rövid üzenetet és szükség esetén SQLSTATE kódot kap. A megszakítás külön útvonal marad. Az eredeti kivétel belső kivételként megmarad, a diagnosztikai napló érzékeny szövegek nélkül rögzíti a technikai adatokat. A metaadatok lekérési hibája nem dobja el az elkészült SQL- és tervelemzést.

A refaktorálás nem módosítja az elemző vagy átíró szabályok feltételeit. A ViewModel további kisebb részekre bontása lehetséges, de a felületi állapot és a dokumentumverziók összehangolása most egy helyen marad.

## Ellenőrzés

- Platformfüggetlen tesztek: SQL/terv helyi feldolgozása, hibás SQL, megszakítás, kiválasztott pár találatai, SQLSTATE, időkorlát és érzékeny hibaüzenetek kizárása.
- Windows Desktop-tesztek: fájlos elemzés konfigurált kapcsolat nélkül, behelyettesített fájlolvasó, valamint a meglévő tervlekérési és elavult eredményekre vonatkozó tesztek.
- A GitHub Actions mindkét tesztprojektet futtatja. Az élő adatbázisos tesztek külön konfigurációt igényelnek.
