# SQL-átírások lefedettségi felülvizsgálata

A feature/broader-sql-rewrites ág a feature/distinct-row-number (60c0545) állapotára épül.
A cél az indokolatlan formai korlátozások feloldása, nem a szemantikai feltételek kikapcsolása.

## Közös bejárás

A predikátumszabályok a WHERE, JOIN ON és HAVING részekben, az AND/OR/NOT
belsejében is működnek. A teljes OR-csomópont továbbra is az OR -> IN szabály
jelöltje, az alatta levő önálló feltételek pedig külön átírhatók.
A SELECT-blokkokat CTE-ben, alkérdésben, származtatott táblában és halmazművelet
ágaiban is bejárjuk. Adatot módosító CTE és zároló SELECT esetén nincs javaslat.

A típusfüggő átírások oszlopát a saját SELECT-blokkban oldjuk fel.
Egy másik, származtatott forrás mellett is azonosítható a minősített közvetlen
táblaoszlop. A CTE kimenetét vagy egy külső korrelált oszlopot nem tévesztjük össze
azonos nevű fizikai táblával/oszloppal. CTE-neveknél konzervatív, dokumentumszintű
ütközésellenőrzést végzünk; ez néhány ártalmatlan esetet is kihagyhat.

## Szabályonkénti eredmény

| Szabály | Bővítés | Megmaradó lényegi feltétel |
|---|---|---|
| DISTINCT -> ROW_NUMBER | JOIN, meglévő CTE, alkérdés, kimeneti kifejezés, GROUP BY/HAVING, ablakfüggvény, ORDER BY, LIMIT/OFFSET/FETCH; metaadatból csillag | Külön mérhető alternatíva; DISTINCT ON nem azonos feladat; részletes korlátok a distinct-row-number.md-ben |
| Összeadás/kivonás | Közös bejárás révén OR/NOT, HAVING, CTE és halmazművelet ágai | Egész literálok int32 tartományban; pontos numeric/egész oszloptípus; eredeti túlcsordulás nem fedhető el |
| COUNT(*) -> EXISTS | Közvetlen táblák JOIN-ja az alkérdésben, új logikai környezetek | Nincs GROUP BY/HAVING/lapozás; COUNT(oszlop) más NULL-szemantika; mellékhatásos szűrés kizárva |
| LIKE literál | Új közös környezetek | ILIKE, aktív wildcard és nem megfelelő típus/kolláció továbbra sem alakítható sima egyenlőséggé |
| Logikai CASE | 1/0 és 0/1 ágak, összehasonlítás 0-val és 1-gyel | Egy logikai oszlop; eltérő ágértékek; IS TRUE / IS NOT TRUE őrzi a NULL kezelését |
| Dátum-cast | <> operátor és új környezetek | Explicit DATE literál, támogatott típus, időzónafüggés megmarad |
| Évkinyerés | <> operátor és új környezetek | Egész év és ismert dátumtípus; nem általános hónap/nap-visszaalakítás |
| date_trunc | Másodperc, perc, óra, hét, negyedév is; =, <>, <, <=, >, >= és fordított alak | Igazolt timestamp, pontos időszakkezdő literál; timestamptz és dinamikus határ kizárva |
| HAVING csoportkulcs | JOIN-os forrás és szövegliterálos összehasonlítás | Egyszerű csoportkulcs; GROUPING SETS/ROLLUP/CUBE és OR-ból kiemelés nem biztonságos |
| OR -> IN | Fordított literál = oszlop alak is, új környezetek | Ugyanaz az oszlop, homogén literálok; vegyes oszlopokat nem vonunk össze |
| Egyelemű IN | NULL, numerikus/logikai literál, paraméter és explicit literál/paraméter-cast | Egyetlen egyszerű érték; függvény, sorérték, tömb és alkérdés nem támogatott |
| Duplikált IN | Új közös környezetek | Homogén, nem NULL egész/szövegliterál; kolláció alapján nem törlünk eltérő szövegeket |
| NOT IN -> NOT EXISTS | AND/OR/NOT részfeltétel, belső szűrés, külső rendezés/lapozás, másodnév nélküli egytáblás alak | Mindkét kulcs NOT NULL; azonos beépített kulcstípus; belső LIMIT továbbra sem írható át |
| LEFT JOIN -> NOT EXISTS | Megmaradó bal oldali AND-szűrések, másodnév nélküli táblák | Jobb oldali NOT NULL oszlop IS NULL tesztje; csak bal oldali kimenet; jobb oldali további szűrés nem mozgatható tetszőlegesen |
| Redundáns DISTINCT | Másodnév nélküli oszlopok és CTE mellett közvetlen tábla | Teljes, igazolt és azonnali elsődleges kulcs kell; egyedi index nem általános helyettesítő |
| DISTINCT JOIN -> EXISTS | Bal oldali WHERE megőrzése | Igazolt bal oldali egyediség és tisztán bal oldali kimenet/szűrés |

A kapcsolati szabályoknál továbbra is explicit séma és friss, megfelelő
kulcs-/NULL-/típuskatalógus szükséges. Öröklődés, partíció és RLS esetén nem
következtetünk az egyszerű tábla kulcsaiból. A meglévő algoritmusok által nem
bizonyított esetekhez az eredményazonossági ellenőrzés önmagában nem jogosít fel
korlátlan automatikus átírásra: az csak az adott adatpillanatot vizsgálja.

## Validáció

- Meglévő regressziós tesztek, az újonnan támogatott esetek pozitív tesztté alakítva.
- Külön negatív tesztek névárnyékolásra, korrelált és származtatott oszlopokra,
  adatmódosító CTE-re, bizonytalan csillagfeloldásra és változó eredményű függvényre.
- Valódi PostgreSQL-integrációs teszt: NULL-ok, ismétlődések, üres eredmény,
  végtelen dátumhatárok, a dátumoperátorok teljes mátrixa, rendezés/lapozás,
  kimeneti oszlopnevek, csoportosítás, kapcsolati átírások.
- CI-ben a PostgreSQL-es lépés minden Rewrite nevű tesztosztályt futtat,
  így a korábbi kapcsolati, összetett és végrehajtási tesztek is részei az ellenőrzésnek.
