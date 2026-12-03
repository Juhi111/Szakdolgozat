# Függvények és eljárások módosítása

A gyors optimalizálás támogatott rutinokhoz `CREATE OR REPLACE FUNCTION` vagy `CREATE OR REPLACE PROCEDURE` előnézetet készít. A teljes megjelenített definíció egy külön, rövid tranzakcióban alkalmazható.

## Kipróbálás

1. Futtasd az [elemzési mintákat](../examples/szakdoga-lab-routines.sql) a tesztadatbázisban.
2. A **Tárolt eljárás keresése** fülön keress a `szakdoga_lab` sémában `spv_demo_` névre.
3. Válassz rutint, add meg a tesztértékeket, majd válaszd az **SQL-javaslatok készítése** gombot.
4. Az **Eredmények** fülön indíts **Ellenőrzés és mérés** műveletet.
5. Nyisd meg a **Rutinmódosítás előnézete** részt. A céladatbázis, a rutin teljes szignatúrája és a teljes módosító SQL is látható.
6. Sikeres, nem üres eredményellenőrzés után az **Alkalmazás az adatbázison** gomb végrehajtja és véglegesíti a módosítást. Siker után újabb mentéshez újra be kell tölteni a rutint.

A tranzakció a módosításkor kezdődik; az előnézet olvasása közben nem tartunk nyitott tranzakciót. Hibánál vagy véglegesítés előtti megszakításnál visszagörgetünk. Ha a COMMIT visszaigazolása kapcsolatvesztés miatt bizonytalan, a felület nem állítja, hogy visszagörgetés történt, és újrabetöltést kér.

## Paraméterek és támogatott rutinok

SQL-nyelvű, egyetlen SELECT-et tartalmazó függvények és csak IN paraméteres SQL-eljárások támogatottak. PL/pgSQL, több utasítás/lekérdezési szint, SECURITY DEFINER, saját SET-beállítás és az előkészítőben nem támogatott paramétertípus esetén automatikus módosítás nem készül.

A mentendő javaslat az eredeti **paraméteres** törzsből készül. A tesztértékek kizárólag a mérési SQL-be kerülnek. Emiatt az átírások száma eltérhet a konkrét értékekkel beillesztett SELECT elemzésétől: a napi mintafüggvény dátumparaméterét nem alakítjuk egy rögzített nap határaivá; a LIKE és az aritmetikai feltétel egyszerűsítése alkalmazható. A paraméternevek, alapértékek, visszatérési típus és a rutin további tulajdonságai megmaradnak. Az SQL formázása és megjegyzései változhatnak.

Az ellenőrzés a megadott paraméterértékekre és aktuális adatokra vonatkozik. Nem bizonyítja az összes lehetséges bemenet helyességét; a részletekben felsorolt alkalmazási feltételeket is figyelembe kell venni.

## Azonosítás és tranzakció

A mentés az elemzéskor rögzített kapcsolaton, OID, séma, név, típus és teljes paraméterszignatúra alapján azonosítja a rutint, és összeveti a frissen lekért definíciót az eredetivel. Nem használ DROP/CREATE műveletsort. Az új definíciót a szolgáltatás újragenerálja és ellenőrzi; tetszőleges, szerkesztett DDL nem küldhető be ezen az útvonalon.

A tranzakció SERIALIZABLE módban fut; az alkalmazás mentéseit rutinonként tranzakciós advisory lock sorosítja. Ez az advisory lock az alkalmazáson kívüli DDL-klienseket nem kényszeríti együttműködésre, ezért párhuzamos külső rutinmódosításra nem ad általános kizárási garanciát. A szerver tulajdonosi és sémajogosultságait nem kerüljük meg.

Automatikus tesztek: paramétermegőrzés, SQL-eljárás, metaadat-ellenőrzés és mérés, tulajdonosi jogosultság, hibás DDL utáni rollback, megszakítás, megváltozott/újralétrehozott rutin elutasítása, felületi előnézet és ismételt mentés tiltása. Az adatbázisos tesztek a CI elkülönített PostgreSQL-példányán tesztszerepkört és eseménytriggert is létrehoznak, majd eltávolítanak.
