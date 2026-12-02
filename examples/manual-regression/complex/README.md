# Hosszabb, több átírást tartalmazó SQL-ek

A korábbi `../00-setup.sql` által létrehozott **spv_playground** sémával működnek. Ha az már létezik, nem kell újratelepíteni. Egyenként vagy az `all.sql` fájlból választhatók ki.

Adatbázisos módban elemezd őket, hogy a típusok és kulcsok is rendelkezésre álljanak. Az összevont javaslat mellett nézd meg a lépések listáját, az eredményellenőrzést és a módosítások külön mérését. Egy lekérdezésben ugyanaz a szabály több helyen is alkalmazható, ezért az előfordulások száma nem feltétlenül egyezik az átírási lépések számával. Nem minden felsorolt részre garantált átírás: a típust, az alakot és a biztonsági feltételeket is ellenőrizzük.

| SQL | Téma | Vizsgálandó részek |
|---|---|---|
| [01.sql](01.sql) | Ügyfélforgalom, több szűrés és HAVING | Évtartomány, aritmetika, ismételt IN-elemek, csoportkulcs HAVING-ből WHERE-be. |
| [02.sql](02.sql) | Ügyfelek létező rendelésekkel | Logikai CASE, LIKE, OR-lista, COUNT–EXISTS, belső aritmetika és dátumcast. |
| [03.sql](03.sql) | CTE-s havi kimutatás | Fizikai táblákra mutató CTE-belső szűrések, HAVING, külső LIKE és CASE. A CTE kimenetére nem következtetünk automatikusan fizikai táblametaadatból. |
| [04.sql](04.sql) | JOIN, DISTINCT és összetett szűrés | Több lokális szűrési átírás és külön DISTINCT–ROW_NUMBER alternatíva. Az EXISTS-csere jobb oldali szűrés miatt korlátozott lehet. |
| [05.sql](05.sql) | Két időszak UNION ALL-lal | Mindkét ágban dátumtartomány, aritmetika és IN-egyszerűsítés; az UNION ALL megmarad. |
| [06.sql](06.sql) | Összetett OR és NOT feltételek | OR/NOT alatt is egyszerűsíthető részek. A zárójelek és NULL-kezelés jelentése maradjon meg. |
| [07.sql](07.sql) | Több korreláló rész egy SELECT-ben | Belső szűrések és a WHERE-beli COUNT írható át. A kimeneti darabszám nem cserélhető EXISTS-re. |
| [08.sql](08.sql) | Vegyes automatikus és kísérleti javaslatok | Aritmetika, dátum és IN automatikusan vizsgálható. LOWER, kezdő % és DISTINCT elhagyása jelentést módosító kísérlet; ne várj eredményegyezést. |
