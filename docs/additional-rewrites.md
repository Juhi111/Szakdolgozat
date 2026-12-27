# Új SQL-átírások és kipróbálható alternatívák

A szabályok a `feature/parser-2-migration` ág közös AST-alapú motorjában szerepelnek. Az automatikus szabályok az SQL-felületen és a rutinból kiemelt SELECT-eknél is működnek. Az alternatívák az SQL-felület külön mérhető javaslatai; nem kerülnek automatikusan a tömeges rutinmódosításba.

## Mi készült?

| Terület | Megoldás | Jelenlegi alkalmazási határ |
|---|---|---|
| Aggregáló CASE | `AGGREGATE_FILTER_REWRITE`: CASE helyett FILTER | Egy WHEN; ELSE NULL vagy hiányzó ELSE; közvetlen oszlop/egész konstans; COUNT, SUM, AVG, MIN, MAX, BOOL_AND/BOOL_OR. DISTINCT megmarad. Ablak, meglévő FILTER, rendezett aggregátum, ismeretlen függvény és ELSE 0 kizárva. |
| Fölösleges GROUP BY oszlopok | `REDUNDANT_GROUP_BY_REWRITE` | Egy közvetlen tábla teljes, érvényes, nem halasztható elsődleges kulcsa alapján. Összetett kulcs támogatott. GROUPING, csoportosítási halmaz, sorszám és kifejezés nem támogatott. |
| Belső rendezés | `INNER_ORDER_BY_REWRITE` | EXISTS vagy közvetlen külső COUNT/MIN/MAX; nincs belső LIMIT/OFFSET, DISTINCT, ablak vagy függvényhívás. A külső ORDER BY megmarad. |
| UNION ALL | `DISJOINT_UNION_ALL_REWRITE` | Két ág ugyanazon tábla azonos oszlopaival, teljes elsődleges kulccsal. Ugyanarra a kimeneti egész oszlopra különböző egész konstansokkal szűrnek. Az ágak egyedisége és különbözősége is igazolt. |
| CTE materializálás | `CTE_INLINING_REWRITE`, külön alternatíva | Explicit MATERIALIZED → NOT MATERIALIZED; nem rekurzív SELECT, függvény/cast, számoló vagy egyéni operátor, LIMIT/OFFSET, DISTINCT, ablak és adatot módosító CTE nélkül. PostgreSQL 12+. |
| JOIN előtti összesítés | `PREAGGREGATE_JOIN_REWRITE`, külön alternatíva | Két közvetlen tábla INNER JOIN-ja. A bal oldal teljes elsődleges kulcsa benne van a kapcsolásban és a csoportosításban. Kimenet: bal oszlopok és közvetlen jobb oldali COUNT/SUM/AVG/MIN/MAX. Nincs WHERE/HAVING/rendezés/lapozás. |
| Korrelált összesítések | `SCALAR_AGGREGATE_JOIN_REWRITE`, külön alternatíva | Egy közvetlen külső tábla; közvetlen kimeneti skalár aggregátumok. Azonos forrású, azonos egyenlőségkapcsolatú összesítések közös GROUP BY + LEFT JOIN-ba kerülnek. Nincs külső szűrés/rendezés/lapozás, belső további szűrés vagy összetett kimeneti kifejezés. |
| Összetett kulcsok | A meglévő EXISTS-szabályok bővítése | AND-dal összekötött, típusazonos kulcsegyenlőségek. Többoszlopos NOT IN-nél minden érintett oszlop igazoltan NOT NULL. OR és részleges kulcsbizonyítás nem elég. |
| DISTINCT → ROW_NUMBER | A meglévő általános megoldás megtartása | Már kezeli a JOIN-t, CTE-t és alkérdést. Új regressziós és élő adatbázisos tesztek ellenőrzik ezeket; nincs második átíró implementáció. |
| OFFSET → keyset | Paraméterezett minta és hívó oldali útmutató a Lapozás tudástári témában | Nem egyenértékű automatikus csere: a hívónak az előző oldal utolsó rendezési értékeit kell átadnia. Tetszőleges oldalszám, NULL és vegyes rendezési irány külön megoldást igényel. |
| Metaadat | A meglévő katalóguspillanatkép és futás előtti újragenerálás újrafelhasználása | A névfeloldás, kulcs, indexállapot, típus, domain, NULL, öröklődés és RLS ellenőrzése közös. Nincs párhuzamos metaadat-lekérő réteg. |

A kulcsbizonyítás jelenleg beépített egész és UUID oszlopokra támaszkodik. Az új JOIN-os összesítések egész és numeric argumentumokat támogatnak; lebegőpontos és egyéni aggregátumokat nem. Ismeretlen vagy megváltozott metaadat esetén nincs végrehajtható javaslat.

## Fontos eredménybeli részletek

- A `SUM(CASE ... ELSE 0 END)` nem azonos a puszta FILTER-es SUM-mal. Nem próbáljuk ezt egy hosszú, nehezen olvasható pótkifejezéssel általánosan átírni.
- A skalár COUNT üres találatnál 0. LEFT JOIN után ezt `COALESCE(..., 0::pg_catalog.int8)` tartja meg; a SUM/AVG hiányzó értéke NULL marad.
- A JOIN-os változatok ugyanazt az aggregáló hívást használják. Nincs SUM(SUM), megváltozott COUNT-típus vagy lebegőpontos újracsoportosítás.
- A csoportosított jobb bemenet EXISTS-szel kizárja a pár nélküli sorokat. Így olyan csoportokon sem végzünk összesítést, amelyeket az eredeti INNER JOIN vagy korreláció kihagyott volna. A plusz létezésvizsgálat költségét is mérni kell.
- Az aktuális adatokon kapott egyezés nem helyettesíti a szabály előfeltételeit. Az alternatívák lassabbak is lehetnek.
- Egy korábban bemutatott, több JOIN-t, korrelált szűrést és aggregátumon kívüli CAST-ot tartalmazó teljes `fn_product_performance` SELECT ezért még nem automatikusan támogatható a skalár JOIN-szabállyal. A szűkebb mintát biztonságosan kezeljük; nem állítjuk, hogy tetszőleges korrelált SQL átalakítható.

## Manuális ellenőrzés

Az [SQL-mintafájl](../examples/additional-rewrites.sql) eleje kizárólag egy külön tesztsémát hoz létre; ezt saját tesztadatbázisban futtasd. A számozott SELECT-eket egyenként töltsd be az alkalmazásba.

1. Az 1–4. példánál ellenőrizd a várt automatikus változtatást és a „Mi változott?” magyarázatot.
2. Az 5–7. példánál válaszd ki a külön alternatívát, és indíts eredményellenőrzést, majd mérést. Ne pusztán a futásidőt nézd.
3. Az utolsó ellenpéldánál ne jelenjen meg CASE → FILTER javaslat az ELSE 0 miatt.
4. Kapcsolat nélkül az AST-ből igazolható szabályok megjelenhetnek; a kulcsot igénylő szabályok ne jelenjenek meg igazolt javaslatként.
5. A tudástárban keress a „FILTER”, „korrelált”, „materializálás” és „lapozás” kifejezésekre.
6. Rutinban a paraméteres CASE → FILTER változatnál a mentési előnézetben paraméternév maradjon, ne a teszteset értéke.

Az automatizált tesztek NULL-os és ismétlődő értékeket, pár nélküli sorokat, összetett kulcsokat, üres jobb oldalt és teljesen üres bemenetet is vizsgálnak. A PostgreSQL-tesztek kétirányú EXCEPT ALL-lal és az eredményoszlopok név-/típusellenőrzésével dolgoznak. A metaadatváltozás futás előtti elutasítását és a rutinparaméter visszaállítását külön tesztek fedik.

## Források és megvalósítás

A PostgreSQL dokumentáció az SQL-jelentéshez szolgál forrásként. Az átírók saját, konzervatív AST-transzformációk a már használt PgSqlParser csomagon; új parser, saját scanner vagy külső kód másolata nem került be.

- [Aggregátumok, FILTER, DISTINCT és NULL](https://www.postgresql.org/docs/18/sql-expressions.html#SYNTAX-AGGREGATES)
- [Aggregátumok visszatérő típusai és üres bemenete](https://www.postgresql.org/docs/18/functions-aggregate.html)
- [GROUP BY és elsődleges kulcson alapuló függés](https://www.postgresql.org/docs/18/sql-select.html#SQL-GROUPBY)
- [JOIN és csoportosítás](https://www.postgresql.org/docs/18/queries-table-expressions.html)
- [EXISTS és soros összehasonlítás](https://www.postgresql.org/docs/18/functions-subquery.html)
- [UNION és UNION ALL](https://www.postgresql.org/docs/18/queries-union.html)
- [CTE materializálás](https://www.postgresql.org/docs/18/queries-with.html#QUERIES-WITH-CTE-MATERIALIZATION)
- [LIMIT/OFFSET](https://www.postgresql.org/docs/18/queries-limit.html)
