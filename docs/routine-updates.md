# Függvények és eljárások optimalizálása

Az egyenkénti és a tömeges vizsgálat ugyanazt az `IRoutineOptimizationService` szolgáltatást használja. Az egyedi kiválasztás egy rutint ad a közös munkafelülethez; a tömeges keresés több rutint gyűjt össze, és sorban ugyanazokat az előkészítési és tesztelési lépéseket hívja meg. Nincs külön, csak a tömeges módhoz tartozó SQL-átíró vagy mérési útvonal.

## Használat

1. A **Függvény vagy eljárás** lapon válassz rutint, majd kattints a **Kiválasztott rutin optimalizálása** gombra. Több rutinhoz az **Összes rutin vizsgálata** nyitja meg ugyanezt a munkafelületet.
2. A javaslat az eredeti teljes definícióból készül. Az **SQL-módosítások** részen láthatók az érintett lekérdezések és az átírás rövid oka.
3. Válassz **külön tesztadatbázist**. Ebben a forráséval egyező sémanevekkel legyenek meg a szükséges táblák és reprezentatív tesztadatok. A program nem másolja át automatikusan az adatbázist. A forráskapcsolat és a tesztkapcsolat nem mutathat ugyanarra az adatbázisra, más szervernéven keresztül sem.
4. Adj meg egy vagy több tesztesetet. A paraméterek SQL-konstansok: például `42`, `'2025-01-01'`, `true`, `NULL`. Az **Új teszteset** gombbal külön bemeneteket adhatsz az elágazásokhoz. Legfeljebb 20 eset futtatható egy rutinon.
5. A **Teljes rutin tesztelése**, illetve **Összes előkészített rutin tesztelése** az egész függvényt vagy eljárást futtatja. A visszaadott eredményt, üzeneteket és az érintett táblák adatváltozásait is összeveti.
6. Sikeres teszt után nyisd meg a **Teljes rutinmódosítás előnézete** részt. A teljes új definíció ellenőrizhető; a mentés külön gombbal történik a forrásadatbázisban. A tömeges teszt nem menti automatikusan a rutinokat.

A tesztkapcsolatnak szüksége van a tesztmásolatok létrehozásához és a rutin által használt táblák eléréséhez szükséges jogosultságokra. A forráskapcsolat a teszt során csak ellenőrzésre szolgál; a forrásrutin módosítása kizárólag a külön mentési lépésben történik.

## SELECT-ek kiemelése és visszaillesztése

A PL/pgSQL feldolgozása a PostgreSQL parserére támaszkodik. A forrásban mért pontos pozíciók alapján csak a kiválasztott SQL-részeket cseréljük ki. A paraméterek, helyi változók, elágazások, ciklusok és az átírt SQL-en kívüli megjegyzések megmaradnak. A tesztértékek nem kerülnek bele a menthető definícióba.

Támogatott alapformák: `RETURN QUERY SELECT`, `SELECT ... INTO [STRICT]`, `FOR ... IN SELECT`, `PERFORM`, valamint egyszerű `INSERT ... SELECT` forráslekérdezések. Értékadásban, feltételben, visszatérési kifejezésben és statikus UPDATE/DELETE/INSERT utasításban lévő zárójeles SELECT-ek is feldolgozhatók, ha a pontos helyük egyértelmű. Bizonytalan, többször azonos alakban szereplő kifejezéseket indoklással változatlanul hagyunk. SQL-nyelvű rutinban több SELECT is feldolgozható. Egy beágyazott SELECT-et nem írunk át kétszer: az átíró a befoglaló lekérdezésen belül is bejárja az SQL-fát.

Csak a meglévő automatikus szabályokból készül visszailleszthető rutinmódosítás. Az eredményt szándékosan megváltoztató opcionális átírások, például a `DISTINCT` elhagyása, nem kerülnek automatikusan a rutinba. Ha egy szabály csak konkrét dátumliterálra alkalmazható, a dátumparamétert nem cseréljük ki a megadott tesztnapra.

## Mit jelent a teljes rutin tesztje?

A program két ideiglenes séma alatt létrehozza az eredeti és a javasolt rutin másolatát a tesztadatbázisban. Mindkét változat ugyanarról az adatállapotról indul. Minden hívás után visszagörgetjük a változásokat, a teljes teszt végén pedig eltávolítjuk a másolatokat is. A tesztszolgáltatásban nincs COMMIT útvonal.

Egy bemelegítő pár után 3 vagy 5 mérési pár fut váltott sorrendben. A kijelzett idő a teljes rutinhívást és eredményének átvételét méri; ez nem egy kiragadott SELECT EXPLAIN-ideje. A táblák összehasonlítására fordított idő nincs benne. A visszaadott sorok sorrendjét is összehasonlítjuk. A rutinokhoz nem készítünk mesterséges, több különálló SELECT-ből összerakott végrehajtási tervet.

Egy kimenet nélküli eljárás is igazolható, ha megfigyelhető adatváltozást vagy üzenetet ad. Ha sem eredmény, sem üzenet, sem adatváltozás nincs, a futás nem oldja fel a mentést. Az egyezés a megadott tesztesetekre vonatkozik; a különböző elágazásokhoz érdemes külön bemeneteket megadni.

## Jelenlegi határok

A statikus SELECT, INSERT, UPDATE és DELETE köré épülő, támogatott beépített típusokat és műveleteket használó SQL- és PL/pgSQL-rutinok tesztelhetők. A dinamikus `EXECUTE`, saját tranzakciókezelés, más rutinok hívása, ideiglenes táblák létrehozása és egyéb DDL most kimarad. Ezeknél a felület kiírja az okot; egy részleges SQL-javaslat nem jelent sikeres teljes rutintesztet.

Saját típusok, külső táblák, öröklődő/particionált táblák, egyéni sorjogosultságok, saját triggerek és bizonyos alapértelmezett vagy számított értékek szintén kizárhatják a tesztet. Egy teszt legfeljebb 20 módosított táblát hasonlít össze; eredményenként és táblánként 500 000 sor / 128 MB a felső határ. Túl nagy adathalmaznál kisebb tesztadatbázist kér a program.

## Mentés és megváltozott állapot

A kapcsolat, tesztérték vagy forrásdefiníció változása érvényteleníti a korábbi ellenőrzést. A szolgáltatás újragenerálja a javaslatot, ellenőrzi a szabályokhoz szükséges oszloptípusokat, majd a szerverről frissen lekért definíciót összeveti az eredetivel. A mentéshez az ugyanebben a munkamenetben sikeresen tesztelt teljes terv szükséges; tetszőleges szerkesztett DDL nem küldhető be.

A mentés `CREATE OR REPLACE` utasítással, rövid SERIALIZABLE tranzakcióban történik. Siker után újabb mentéshez újra be kell tölteni a rutint. Hibánál visszagörgetünk. Ha a COMMIT visszaigazolása kapcsolatvesztés miatt bizonytalan, a felület újrabetöltést kér, nem állítja, hogy biztosan visszagörgetés történt. Az alkalmazás saját mentéseit rutinonként advisory lock sorosítja; a külső DDL-klienseknek ezt a zárat nem kötelező használniuk.

## Fejlesztői ellenőrzés

A `PlpgsqlExtractionTests` a forráspozíciókat, idézett szövegeket, változókat és a visszaillesztést ellenőrzi. A `RoutineFullExecutionIntegrationTests` teljes függvény- és eljáráshívásokat, kimeneteket, adatváltozásokat, hibát és megszakítást tesztel. A `RoutineOptimizationPipelineTests` a közös előkészítés–teszt–mentés folyamatot és az elavult eredmény elutasítását vizsgálja. A Desktop és hordozható ViewModel tesztek az egyedi és tömeges belépési pont azonosságát is ellenőrzik.

Az adatbázisos tesztekhez a `SQLPLAN_METADATA_TEST_CONNECTION` szükséges. A `SQLPLAN_ROUTINE_TEST_CONNECTION` külön tesztadatbázist adhat meg; ha hiányzik, a pipeline teszt ideiglenes külön adatbázist hoz létre és a végén törli, amihez CREATE DATABASE jogosultság kell. Ezek a tesztek kizárólag erre kijelölt fejlesztői adatbázisokon futtathatók.
