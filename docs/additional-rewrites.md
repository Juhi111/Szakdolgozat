# Új SQL-átírások és kipróbálható alternatívák

A szabályok a `feature/parser-2-migration` ág közös AST-alapú motorjában szerepelnek. Az automatikus szabályok az SQL-felületen és a rutinból kiemelt SELECT-eknél is működnek. Az alternatívák az SQL-felület külön mérhető javaslatai; nem kerülnek automatikusan a tömeges rutinmódosításba.

## Mi készült?

| Terület | Megoldás | Jelenlegi alkalmazási határ |
|---|---|---|
| Aggregáló CASE | `AGGREGATE_FILTER_REWRITE`: CASE helyett FILTER | Egy WHEN; ELSE NULL vagy hiányzó ELSE; közvetlen oszlop/egész konstans; COUNT, SUM, AVG, MIN, MAX, BOOL_AND/BOOL_OR. DISTINCT megmarad. Ablak, meglévő FILTER, rendezett aggregátum, ismeretlen függvény és ELSE 0 kizárva. |
| Fölösleges GROUP BY oszlopok | `REDUNDANT_GROUP_BY_REWRITE` | Egy közvetlen tábla teljes, érvényes, nem halasztható elsődleges kulcsa alapján. Összetett kulcs támogatott. GROUPING, csoportosítási halmaz, sorszám és kifejezés nem támogatott. |
| Belső rendezés | `INNER_ORDER_BY_REWRITE` | Közvetlen külső COUNT/MIN/MAX; az EXISTS külön szabályhoz tartozik; nincs belső LIMIT/OFFSET, DISTINCT, ablak vagy függvényhívás. A külső ORDER BY megmarad. |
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

## További hat átírás és két figyelmeztetés

| Szabály | Példa / hatás | Mikor engedjük? |
|---|---|---|
| `COUNT_EXISTENCE_REWRITE` bővítése | `COUNT(o.amount)>0` → EXISTS, az `o.amount IS DISTINCT FROM NULL` feltétellel | Minősített, a belső közvetlen táblához tartozó oszlop. A NULL-érték kimarad, a NULL-mezőket tartalmazó nem NULL rekord továbbra is számít. COUNT(DISTINCT), FILTER, csoportosítás, külső oszlop és tetszőleges kifejezés kimarad. A =0 jellegű feltételek NOT EXISTS-t kapnak. |
| `COALESCE_FILTER_REWRITE` | `COALESCE(amount,0)>10` → `amount>10` | Igazolt beépített egész/numeric oszlop és egész konstansok. A helyettesítő érték nem teljesítheti a feltételt. Csak közvetlen WHERE vagy annak AND-tagja; NOT/OR és kimeneti logikai kifejezés nem támogatott. |
| `GROUPED_DISTINCT_REWRITE` | Teljes csoportkulcsot tartalmazó SELECT DISTINCT → SELECT | Minden GROUP BY oszlop azonos alakban kimeneti oszlop is. Nincs GROUPING SETS, DISTINCT ON, ablak vagy sorokat többszöröző függvény. A vetület csak közvetlen oszlopokat és támogatott aggregátumokat tartalmaz. |
| `EXISTS_SIMPLIFICATION_REWRITE` | `EXISTS(SELECT DISTINCT id … ORDER BY id LIMIT 1)` → `EXISTS(SELECT 1 …)` | Egyszerű, közvetlen táblás SELECT; pozitív egész LIMIT. LIMIT 0, OFFSET, DISTINCT ON, csoportosítás, aggregátum, ablak, függvény, zárolás, halmazművelet és további alkérdés kimarad. NOT EXISTS alatt is használható. |
| `MERGE_IN_REWRITE` | `id IN (1,2) AND id IN (2,3)` → `id IN (2)` | Igazolt egész/numeric oszlop, NULL nélküli egész konstanslisták. Közvetlen WHERE/AND-metszet vagy WHERE-ben, illetve AND-tagként szereplő OR-unió. Üres AND-metszetnél FALSE. NULL-t, paramétert, szöveges összehasonlítást és NOT-környezetet nem általánosítunk. |
| `LEFT_JOIN_INNER_REWRITE` | A jobb oldali oszlop WHERE-összehasonlítása mellett LEFT JOIN → INNER JOIN | Két igazolt közvetlen tábla, beépített típusú oszlopok, egyszerű egyenlőségkapcsolás és NULL-t kizáró összehasonlítás. A WHERE a helyén marad; nem kerül az ON-ba. Az ismétlődő párok és a jobb oldali kimeneti oszlopok is megmaradnak. |
| `COUNT_CASE_NON_NULL` — csak jelzés | `COUNT(CASE WHEN … THEN 1 ELSE 0 END)` | Minden ág nem NULL konstans; a 0-t is számoljuk. Nincs automatikus FILTER-re csere, mert az eltérő eredményt adhat. DISTINCT vagy NULL/dinamikus ágeredmény esetén nem jelzünk. |
| `UNORDERED_AGGREGATE` — csak jelzés | `array_agg` / `string_agg` saját ORDER BY nélkül | Ha fontos az elemek sorrendje, azt az aggregátumban kell megadni. A kívánt rendezést nem találgatjuk. Ablakos hívást és saját ORDER BY-t tartalmazó aggregátumot kihagyunk. A jelzés önmagában nem jelent hibás eredményt. |

A COALESCE, IN és LEFT JOIN szabály friss metaadatot igényel; kapcsolat nélkül nem ad igazoltnak tekintett javaslatot. A csoportosított DISTINCT, EXISTS és COUNT egyszerűsítése AST alapján is felismerhető. A rutinparaméterek támogatott beépített típusjelölése megmarad; az általános oszlopkonverziót nem kezeljük ugyanígy. A beépített műveletek szokásos jelentését feltételezzük, ahogy a többi szabály is.

A korábbi EXISTS-beli ORDER BY eltávolítása átkerült az új EXISTS-szabályba; a régi megkettőzött kódot töröltük. A LEFT JOIN figyelmeztetés és átírás közös mintafelismerőt használ. Nem került be új csomag vagy külön SQL-feldolgozó.

### Az új példák manuális kipróbálása

Az [SQL-mintafájl](../examples/additional-rewrites.sql) 8–15. példáit egyenként töltsd be. A 8–13. esetnél legyen meg a fenti változás, és az eredményellenőrzés egyezést mutasson. Több szabály összeépülhet: az egyelemű IN további lépésben egyenlőséggé egyszerűsödhet. A 14–15. példánál a Részletekben jelenjen meg a figyelmeztetés, automatikus javítás nélkül.

Külön ellenpéldák: `COALESCE(amount,0)=0` ne veszítse el a NULL-kezelést; `EXISTS(SELECT count(*) FROM orders)` és `EXISTS(SELECT id FROM orders LIMIT 0)` ne legyen egyszerű SELECT 1-re cserélve; csoportkulcs nélküli `SELECT DISTINCT count(*) … GROUP BY customer_id` tartsa meg a DISTINCT-et. `LEFT JOIN … WHERE o.id IS NULL` ne váljon INNER JOIN-ná (más, anti-join szabály ettől még alkalmazható).

Az automatizált tesztek az új szabályok mellett a visszautasított alakokat, a metaadat futás előtti újraellenőrzését és a rutin paraméterneveinek visszaállítását is ellenőrzik. Az élő PostgreSQL-tesztek a nem NULL rekordon belüli NULL mezőket, az ismétlődő adatokat, az üres belső táblát és a teljesen üres bemenetet is lefedik.

### További források

Az ötletekhez a jOOQ dokumentált transzformációit is felhasználtuk, saját PostgreSQL AST-megvalósítással és az itt felsorolt szűkítésekkel. Nem a jOOQ kódját másoltuk át.

- [jOOQ: COUNT(expression) létezésvizsgálat](https://www.jooq.org/doc/latest/manual/sql-building/queryparts/sql-transformation/transform-patterns/transform-patterns-scalar-subquery-count-expression-gt-zero/)
- [jOOQ: fölösleges DISTINCT](https://www.jooq.org/doc/latest/manual/sql-building/queryparts/sql-transformation/transform-patterns/transform-patterns-unnecessary-distinct/)
- [jOOQ: fölösleges EXISTS-elemek](https://www.jooq.org/doc/latest/manual/sql-building/queryparts/sql-transformation/transform-patterns/transform-patterns-unnecessary-exists-subquery-clauses/)
- [jOOQ: IN-feltételek összevonása](https://www.jooq.org/doc/latest/manual/sql-building/queryparts/sql-transformation/transform-patterns/transform-patterns-merge-in-predicates/)
- [PostgreSQL: COALESCE](https://www.postgresql.org/docs/18/functions-conditional.html#FUNCTIONS-COALESCE-NVL-IFNULL)
- [PostgreSQL: NULL és összetett értékek összehasonlítása](https://www.postgresql.org/docs/18/functions-comparison.html)
- [PostgreSQL: LEFT JOIN és a WHERE helye](https://www.postgresql.org/docs/18/queries-table-expressions.html#QUERIES-JOIN)
- [PostgreSQL: COUNT, array_agg, string_agg és rendezés](https://www.postgresql.org/docs/18/functions-aggregate.html)

## Listák, rendezés és számlálás további egyszerűsítései

| Szabály | Példa | Alkalmazási határ |
|---|---|---|
| `AND_TO_NOT_IN_REWRITE` | `id<>1 AND id<>2` → `id NOT IN (1,2)` | Azonos közvetlen oszlop, azonos fajtájú, nem NULL egész/szövegkonstansok. A többi AND-tag megmarad. A NULL oszlopérték logikai jelentése is megmarad, így NOT alatt is kezelhető. Változó, függvény, cast és egyéni operátor nem kerül a listába. |
| `MERGE_IN_REWRITE` bővítése | `id IN (1,2) OR id IN (2,3)` → `id IN (1,2,3)` | A meglévő AND-metszet közös kódját használja. Igazolt beépített egész/numeric oszlop és egész listák; a WHERE OR-ja vagy egy AND-tagban szereplő OR támogatott. A többi OR-ág és AND-tag megmarad. NOT alá nem lépünk. |
| `DUPLICATE_ORDER_BY_REWRITE` | `ORDER BY o.id,o.id,o.name` → `ORDER BY o.id,o.name` | Azonos alakú közvetlen oszlophivatkozások, alapértelmezett összehasonlítással. Az első előfordulás iránya és NULL-rendezése marad. Sorszám, kifejezés, explicit COLLATE és USING operátor kimarad. SELECT-szintű rendezés, nem ablak- vagy aggregátumon belüli ORDER BY. |
| `COUNT_CONSTANT_REWRITE` | `COUNT(1)` → `COUNT(*)` | Nem NULL egész literál; nincs DISTINCT, cast, VARIADIC vagy aggregátumon belüli ORDER BY. A meglévő FILTER, OVER és ablakkeret megmarad. COUNT(NULL), COUNT(oszlop), COUNT(DISTINCT 1) nem ilyen csere. |
| `COUNT_AFTER_LEFT_JOIN` — csak jelzés | Bal oldali csoportonkénti COUNT(*) egy LEFT JOIN után | Két közvetlen tábla, bal oldali minősített csoportkulcsok, közvetlen COUNT(*) vagy COUNT(egész konstans) kimenet. WHERE, HAVING, FILTER és ablak nélkül. A hiányzó jobb oldali pár is adhat egy számolt sort; üzleti szándék nélkül nem cseréljük COUNT(jobb_azonosító)-ra. |
| `INTEGER_DIVISION` — csak jelzés | `3/10*100` → 0 | Egész literáloknál és explicit egész castnál biztos, közvetlen oszlopoknál feltételes jelzés. Egyértelmű, közvetlen táblához tartozó friss metaadat megerősíti vagy cáfolja a két egész operandust. Ismeretlen domain, függvény vagy más lekérdezési szint típusa nem igazolható így. |

Az egyszerűsítések elsősorban az SQL érthetőségét javítják; változatlan végrehajtási terv is jó eredmény lehet. A két figyelmeztetés nem állítja, hogy az SQL hibás, és nem ad automatikus, eredményt megváltoztató javítást. Egészosztásnál az operandust kell az osztás **előtt** átalakítani, ha törtrészre van szükség: az eredmény utólagos castja késő.

A [mintafájl](../examples/additional-rewrites.sql) **16–21. példái** mutatják az új eseteket. Kapcsolattal a 16–19. lekérdezésnél ellenőrizd az átírást és az eredményegyezést. A 18.-nál a rendezett sorok sorrendje is maradjon meg. A 20.-nál nézd meg a rendelés nélküli ügyfél számlálását; a 21.-nél hasonlítsd össze az egész és numeric osztást. A figyelmeztetés mellett nem jelenhet meg automatikus szemantikai javítás. Az IN-unió metaadat nélkül nem javasolható; a másik három átírás offline is felismerhető.

A tesztek NULL-os és ismétlődő értékeket, üres táblákat, nem támogatott alakokat, kombinált szabályfuttatást és rutinparaméter-visszaállítást fednek le. A PostgreSQL-tesztek a rendezésnél a visszaadott sorok **sorrendjét** is ellenőrzik a kétirányú EXCEPT ALL és oszlopnév-/típusellenőrzés mellett.

Források; saját megvalósítás a meglévő PgSqlParser AST-n, új külső csomag nélkül:

- [jOOQ: AND → NOT IN](https://www.jooq.org/doc/latest/manual/sql-building/queryparts/sql-transformation/transform-patterns/transform-patterns-and-ne-to-not-in/)
- [jOOQ: IN-listák összevonása](https://www.jooq.org/doc/latest/manual/sql-building/queryparts/sql-transformation/transform-patterns/transform-patterns-merge-in-predicates/)
- [jOOQ: ismétlődő ORDER BY elemek](https://www.jooq.org/doc/latest/manual/sql-building/queryparts/sql-transformation/transform-patterns/transform-patterns-unnecessary-order-by-expressions/)
- [jOOQ: COUNT konstanson](https://www.jooq.org/doc/latest/manual/sql-building/queryparts/sql-transformation/transform-patterns/transform-patterns-count-constant/)
- [PostgreSQL: rendezés](https://www.postgresql.org/docs/18/queries-order.html)
- [PostgreSQL: COUNT](https://www.postgresql.org/docs/18/functions-aggregate.html)
- [PostgreSQL: külső kapcsolások](https://www.postgresql.org/docs/18/queries-table-expressions.html#QUERIES-JOIN)
- [PostgreSQL: egészosztás](https://www.postgresql.org/docs/18/functions-math.html)
