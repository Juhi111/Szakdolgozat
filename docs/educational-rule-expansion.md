# Edukatív szabálybővítés

Kiinduló ág: `feature/educational-analysis-workflow`.
Fejlesztési ág: `feature/educational-rule-expansion`.

## Mit lehet látni a felületen?

Az SQL-megfigyelések között, offline elemzésnél is megjelenik:

- **Dátumos BETWEEN-határ:** a zárónap éjfele és teljes napja közötti különbség. Ismeretlen oszloptípus esetén a szöveg feltételes; az elemző nem állítja, hogy egy oszlop időbélyeg pusztán a neve alapján.
- **LEFT JOIN utáni szűrés:** a jobb oldali oszlopot összehasonlító WHERE-feltétel a szokásos operátorokkal kizárja a pár nélküli sorokat. Az ON-ba helyezés eredményt változtathat.
- **DISTINCT ON sorválasztás:** nincs ORDER BY, vagy az csak a csoportosító oszlopokat rendezi. A jelzés feltételezi, hogy lehet több eltérő sor; nem igazol adatbeli duplikációt. Csak csoportkulcsokat kiíró lekérdezésnél nincs jelzés.

A mért végrehajtási terv megfigyelései között:

- **CTE utólagos szűrése:** a konfigurált eldobásszámot és arányt elérő CTE Scan célzott magyarázatot kap, a generikus szűrési találat helyett. A név és Filter mező is szükséges. Nincs automatikus NOT MATERIALIZED, és a szöveg nem állítja, hogy a CTE-t teljesen kiértékelték vagy explicit MATERIALIZED szerepelt az SQL-ben.
- **JIT és tervezési idő:** a meglévő szabályok magyarázata bővült; nem jött létre második, duplikált szabály. A JIT a végrehajtási idő része. A tervezés külön szakasz. Abszolút és arányos küszöb együtt szükséges; párhuzamos tervnél nincs JIT-falióraarány.

Az SQL-hez kapcsolódó indexmetaadatok között, az adatbázisadatok lekérése után:

- **Trigramindex:** egy közvetlen táblás, alkérdezés nélküli SELECT, közvetlen oszlop LIKE/ILIKE kezdő helyettesítő karakterrel. A jelölteket használhatóság, GIN/GiST módszer, oszlop, operátorosztály és annak pg_trgm bővítményhez tartozása alapján keresi. Külön jelzi a részleges indexet és a tervben megnevezett indexet. A tervben szereplés nem bizonyít futást.
- Rövid mintánál nem ígér gyorsulást. A három egymást követő betű/szám ellenőrzés konzervatív előszűrés, nem a szerver trigramkinyerő algoritmusának másolata.

## Tudatos korlátok

A szemantikai megfigyelések nem indítanak automatikus átírást. A következő zárónap, a JOIN-feltétel áthelyezése és a sorválasztási sorrend üzleti döntés.

A LEFT JOIN szabály első változata két közvetlen táblát, minősített oszlopot és felső szintű AND-tagban lévő egyszerű összehasonlítást kezel. OR, NOT, CTE, USING, NATURAL és összetett JOIN esetén nem találgat.

A DISTINCT ON szabály első változata oszlopos csoportosításra korlátozódik. További rendezési kifejezés esetén nem állítja sem annak egyediségét, sem a sorválasztás bizonytalanságát.

A trigramvizsgálat nem illeszt kifejezésindexeket, nem értékeli ki a részleges index predikátumát, és nem hoz létre indexet. Egyéni ESCAPE, paraméteres minta, negatív LIKE, illetve függvényes bal oldal kimarad. Ezek támogatása később külön bővíthető.

## Ellenőrzés

- `EducationalRuleExpansionTests`: pozitív/negatív AST-esetek, scope, forráspozíció, naptári határok, CTE-mérés, operátorosztály és időarány-küszöbök.
- `EducationalRulesLiveTests`: külön tesztsémán valódi PostgreSQL-katalógus, INCLUDE-kulcs, pg_trgm index, materializált CTE és dátumhatár.
- `EducationalRuleRegistrationTests`: az alkalmazás éles szabálygyára mindhárom új szemantikai jelzést beköti.
- A részletes felismerési szerződések a `RuleCatalog` bejegyzéseiben szerepelnek.

## Szakmai források

- https://wiki.postgresql.org/wiki/Don't_Do_This#Don't_use_BETWEEN_(especially_with_timestamps)
- https://www.postgresql.org/docs/18/queries-table-expressions.html
- https://www.postgresql.org/docs/18/queries-select-lists.html
- https://www.postgresql.org/docs/18/queries-with.html
- https://www.postgresql.org/docs/18/jit-decision.html
- https://www.postgresql.org/docs/18/sql-explain.html
- https://www.postgresql.org/docs/18/pgtrgm.html
