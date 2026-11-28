# Bizonyítékokra épülő szabálybővítés

A csomag a korábbi elemzési és összehasonlítási folyamatba épül. Nem változtatja meg a futtatási jogosultságokat, és nem hoz létre indexet a felhasználó adatbázisában.

## Új vizsgálatok

| Azonosító | Észlelés | Mit nem állítunk? |
|---|---|---|
| `DATE_TRUNC_IN_PREDICATE` | WHERE/ON feltételben közvetlen oszlopot csonkoló date_trunc | Nem bizonyítjuk, hogy emiatt nincs indexhasználat. |
| `CORRELATED_SCALAR_SUBQUERY` | Közvetlen felső szintű skalár kimenet, egyértelmű minősített külső hivatkozással | Az SQL-ből nem állapítjuk meg a tényleges futásszámot. |
| `REPEATED_SUBPLAN` | Legalább 100 végrehajtás és 10 ms összesített inkluzív munkaidő | Nem kizárólagos idő; nem adható hozzá a szülő vagy más dolgozó idejéhez. |
| `CORRELATED_SCALAR_WITH_REPEATED_SUBPLAN` | A VERBOSE Output megfelelő pozíciója pontosan a megtalált SubPlan nevét tartalmazza | Hiányzó vagy kétértelmű adatnál nem találgatunk. |
| `HIGH_JOIN_FILTER_REMOVAL` | A join szűrése sok sorpárt dob el | Ez nem bizonyít hibás JOIN-t vagy konkrét feltételtípust. |
| `HIGH_INDEX_RECHECK_REMOVAL` | Az index újraellenőrzése sok jelöltet kizár | Nem minden Recheck Cond jelent költséges újraellenőrzést. |
| `FOREIGN_KEY_INDEX_CANDIDATE` | A hivatkozó FK-oszlopokat nem fedi le megfelelő B-tree kezdő kulcssor | Más indexmegoldás is alkalmazható; az indexhiány önmagában nem hiba. |
| `HIGH_PLANNING_SHARE` | Legalább 10 ms és a planning + execution összeg legalább 25%-a tervezés | Nem kliensoldali vagy hálózati idő. |
| `HIGH_JIT_SHARE` | Soros tervben legalább 10 ms és a végrehajtás legalább 20%-a JIT | Nem bizonyítjuk, hogy JIT nélkül gyorsabb lenne. |

A két új eldobási szabály a meglévő `HighFilterRemoval.MinimumRemovedRows` konfigurált küszöbét használja (alapértelmezésben 10000); arányszámot nem képezünk olyan nevezővel, amely nem az összes vizsgált jelöltet mutatja. A dolgozók méréseit nem adjuk hozzá újra a csomópont összesített adatához. Párhuzamos terv JIT-időarányát nem értékeljük falióra-időként.

A részletes, programból is lekérhető szerződések a `RuleCatalog` osztályban találhatók: észlelés, elnyomási esetek, átírási feltételek, tervbizonyíték és hivatalos dokumentáció. A katalógus ezt az új csomagot fedi; a régi szabályok részletes leírásának migrálása nem történt meg.

## Új automatikus SQL-alternatíva

`DATE_TRUNC_RANGE_REWRITE`: nap/hónap/év egyenlőségi feltételét alakítja `[kezdő, következő kezdő)` intervallummá. Például:

```sql
-- Az oszlop típusa pg_catalog.timestamp.
WHERE date_trunc('month', e.occurred_at) = TIMESTAMP '2024-02-01'
-- Javaslat:
WHERE e.occurred_at >= TIMESTAMP '2024-02-01'
  AND e.occurred_at < TIMESTAMP '2024-03-01'
```

A szintaktikai jelölt offline is előállítható, de a tervlekérés és tényleges futtatás csak igazolt `timestamp without time zone` oszloppal engedélyezett. Hiányzó szolgáltatás, sikertelen metaadat-lekérés, ismeretlen típus, domain, `date` és `timestamptz` esetén a javaslat nem fut. Az ellenőrzés előtt az átírást újra előállítjuk; nem támaszkodunk csak a jelölt tárolt típusfeltételére.

Csak egyértelmű, típusos ISO DATE/TIMESTAMP literál, az időszak pontos kezdete támogatott. Extra időzónaargumentum, dinamikus határ, egyéni sémájú függvény, eltolt határ, nem egyenlőségi operátor, illetve 9998 feletti év kimarad. A szabály része a meglévő többlépéses átírásnak és a lépésenkénti mérésnek. A gyorsulást továbbra is mérni kell.

Nem került be általános `to_char`/`EXTRACT(month/day)` átírás, OR → UNION ALL csere, NULL-kezelést megváltoztató csere, automatikus JOIN-átírás vagy indexlétrehozás.

## Bizonyítékmodell és megjelenítés

A találatok opcionális `FindingAssessment` adatot hordoznak: forrás (SQL, mért/becsült terv, metaadat), bizonyosság, SQL-forráspozíció, terven belüli csomópontútvonal, mért érték és mértékegység. A meglévő SQL-/tervszolgáltatások a régi találatokat is ellátják alapbizonyítékkal. A régi kombinált találatoknál ez az új mező opcionális marad. Az inkluzív csomópontidőt külön nevezzük meg; nem számolunk belőle pontatlan kizárólagos időt vagy összesített gyorsulást.

A bizonyíték az előzmény JSON-jába is bekerül; a korábbi, mező nélküli előzmények tovább olvashatók. Az FK-javaslat az „Adatbázis alapján pontosított javaslatok” részben látható és a meglévő PDF-folyamatban is megmarad. A DDL-minta szöveges javaslat, nem a SELECT-futtató bemenete. Az új SQL-/tervtalálatok rövid, közérthető értékelést és külön részletes indoklást kapnak. Új vizualizáció még nincs.

## Kipróbálás

Az `examples/evidence-rules` mappában a három SQL-hez tényleges PostgreSQL 17.12 futtatásból származó EXPLAIN JSON található. A szerver pontos verziója a `capture-version.txt` fájlban szerepel. A mért idők egy adott tesztgépre és futásra vonatkoznak.

1. **Offline:** az azonos nevű `.sql` és `.explain.json` párost töltsd be, párosítsd, majd elemezd.
2. **DB-kapcsolattal:** külön tesztadatbázisban futtasd az `01-setup.sql` fájlt pgAdminból. A script nem töröl meglévő sémát; ütközéskor állj meg. Ezután válaszd ezt az adatbázist az alkalmazásban, és a példákhoz kérj mért tervet.
3. `02-date-trunc.sql`: dátumcsonkolási találat, összevont dátum- és aritmetikai javaslat. Az időbélyeg típusának ellenőrzése után futtatható.
4. `03-correlated-subquery.sql`: korreláló kimeneti alkérdés; a mellékelt tervben 200 SubPlan-végrehajtás és az SQL–terv kapcsolat is felismerhető. Új mérésnél a 10 ms küszöb miatt a tervjelzés gépfüggő.
5. `04-join-filter.sql`: sok eldobott sorpár a kapcsolásban. Ez egy szándékosan költséges bemutatófeltétel, nem automatikusan átírandó üzleti lekérdezés.
6. DB-módban az `events.customer_id` idegen kulcshoz indexjelölt jelenik meg. Ha a tesztadatbázisban létrehozol egy `(customer_id, occurred_at)` indexet és új elemzést kérsz, ez a javaslat eltűnik.

A tesztek ellenőrzik a hiányzó/hibás mérési adatokat, az alias-árnyékolást, a pontos Output–SubPlan illesztést, a párhuzamos JIT kizárását, az indexkulcsok/INCLUDE/részleges indexek kezelését és az előzmény szerializálását. Az opcionális élő teszt NULL-okkal, ismétlődésekkel, végtelen dátumokkal, szökőnappal és több munkamenet-időzónával ellenőrzi a dátumátírást.
