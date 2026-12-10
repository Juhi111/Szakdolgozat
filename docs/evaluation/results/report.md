# SQL-átírások kontrollált értékelése

7 pozitív és 7 negatív kontroll. Felismert pozitív: 7/7; nem várt javaslat a negatívakon: 0/7; ellenőrzött eredményegyezés: 7/7.

Ezek kézzel kiválasztott kontrollok, nem független, reprezentatív lekérdezésminta. A számok a minták elvárt felismerését jellemzik; nem általános precision/recall, biztonsági garancia vagy tartós gyorsulás.

| Eset | Javaslat / elvárt | Eredmény | Eredeti ms | Javasolt ms | Azonos műveletfa |
| --- | --- | --- | ---: | ---: | --- |
| date-cast-positive | 1 / 1 | MatchingRows | 8.761 | 0.172 | nem |
| date-cast-negative | 0 / 0 | Nem futtattuk | — | — | — |
| date-trunc-positive | 1 / 1 | MatchingRows | 7.897 | 0.780 | nem |
| date-trunc-negative | 0 / 0 | Nem futtattuk | — | — | — |
| having-positive | 1 / 1 | MatchingRows | 0.344 | 0.331 | igen |
| having-negative | 0 / 0 | Nem futtattuk | — | — | — |
| not-in-positive | 1 / 1 | MatchingRows | 13.935 | 11.246 | nem |
| not-in-negative | 0 / 0 | Nem futtattuk | — | — | — |
| left-anti-positive | 1 / 1 | MatchingRows | 11.805 | 10.747 | nem |
| left-anti-negative | 0 / 0 | Nem futtattuk | — | — | — |
| distinct-key-positive | 1 / 1 | MatchingRows | 2.114 | 0.648 | nem |
| distinct-key-negative | 0 / 0 | Nem futtattuk | — | — | — |
| row-number-positive | 1 / 1 | MatchingRows | 0.996 | 2.013 | nem |
| row-number-negative | 0 / 0 | Nem futtattuk | — | — | — |

A műveletfa-egyezés a művelettípusok, kapcsolási/aggregálási módok, táblák, indexek és gyermekágak azonossága. Nem hasonlítja össze a feltételeket, becsléseket, költségeket és időket, így nem bizonyít teljes tervazonosságot.

## Mérési környezet

| Adat | Érték |
| --- | --- |
| captured_at_utc | 2026-12-10T15:14:15.5334347+00:00 |
| source_revision | 2fdbf0f1b56d41cbe2336897279e2675240208a8 |
| runtime | .NET 8.0.34 |
| client_os | Debian GNU/Linux 13 (trixie) |
| client_visible_processors | 9 |
| data | customers=5000; orders=50000; nullable_orders=50001; nincs véletlen adatgenerálás |
| measurement | 5 váltott sorrendű mérési pár, egy bemelegítő pár után; csak olvasható REPEATABLE READ |
| application_overrides | search_path=pg_catalog,<mérési séma>,pg_temp; statement_timeout=10s; lock_timeout=3s |
| postgresql | PostgreSQL 17.12 (Debian 17.12-0+deb13u1) on x86_64-pc-linux-gnu, compiled by gcc (Debian 14.2.0-19) 14.2.0, 64-bit |
| DateStyle | ISO, MDY |
| TimeZone | Europe/Budapest |
| effective_cache_size | 524288 8kB |
| jit | on |
| max_parallel_workers_per_gather | 2 |
| random_page_cost | 4 |
| seq_page_cost | 1 |
| shared_buffers | 16384 8kB |
| work_mem | 4096 kB |

A felsorolt szerverbeállítások a felkészítő kapcsolatból származnak; az alkalmazás mérési tranzakciójának külön beállításait az application_overrides sor mutatja. A kliens processzorszáma nem a PostgreSQL-szerver hardverleírása.

## date-cast-positive

Szabály: `DATE_CAST_RANGE_REWRITE`. Napi szűrés beépített timestamp oszlopon.

```sql
SELECT o.id, o.amount FROM spv_rule_evaluation.orders o WHERE o.ordered_at::date = DATE '2024-06-15'
```

Javaslat:

```sql
SELECT o.id, o.amount FROM spv_rule_evaluation.orders o WHERE o.ordered_at >= '2024-06-15'::date AND o.ordered_at < '2024-06-16'::date
```

Most a javasolt SQL 98.0%-kal rövidebb ideig futott: 8.761 → 0.172 ms.

## date-cast-negative

Szabály: `DATE_CAST_RANGE_REWRITE`. A nem ISO dátumszöveg értelmezése DateStyle-függő.

```sql
SELECT o.id FROM spv_rule_evaluation.orders o WHERE o.ordered_at::date = DATE '06/07/2024'
```

## date-trunc-positive

Szabály: `DATE_TRUNC_RANGE_REWRITE`. A havi határ időszakkezdő.

```sql
SELECT o.id FROM spv_rule_evaluation.orders o WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-06-01'
```

Javaslat:

```sql
SELECT o.id FROM spv_rule_evaluation.orders o WHERE o.ordered_at >= '2024-06-01 00:00:00'::timestamp AND o.ordered_at < '2024-07-01 00:00:00'::timestamp
```

Most a javasolt SQL 90.1%-kal rövidebb ideig futott: 7.897 → 0.780 ms.

## date-trunc-negative

Szabály: `DATE_TRUNC_RANGE_REWRITE`. A havi határ nem időszakkezdő; ehhez a literálmintához nincs átírás.

```sql
SELECT o.id FROM spv_rule_evaluation.orders o WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-06-02'
```

## having-positive

Szabály: `HAVING_GROUP_KEY_REWRITE`. Közvetlen csoportosító oszlop szűrése.

```sql
SELECT c.cohort, count(*) AS n FROM spv_rule_evaluation.customers c GROUP BY c.cohort HAVING c.cohort = 3
```

Javaslat:

```sql
SELECT c.cohort, count(*) AS n FROM spv_rule_evaluation.customers c WHERE c.cohort = 3 GROUP BY c.cohort
```

A mérések alapján nincs egyértelmű különbség: 0.344 → 0.331 ms. Érdemes újramérni. Mindkét futás 1 ms alatti; a különbség időben nagyon kicsi.

## having-negative

Szabály: `HAVING_GROUP_KEY_REWRITE`. Az aggregált eredmény szűrését nem helyezhetjük a csoportosítás elé.

```sql
SELECT c.cohort, count(*) AS n FROM spv_rule_evaluation.customers c GROUP BY c.cohort HAVING count(*) > 10
```

## not-in-positive

Szabály: `NOT_IN_EXISTS_REWRITE`. Mindkét bigint kulcs NOT NULL; a belső halmaz ismétlődéseket is tartalmaz.

```sql
SELECT c.id FROM spv_rule_evaluation.customers c WHERE c.id NOT IN (SELECT o.customer_id FROM spv_rule_evaluation.orders o)
```

Javaslat:

```sql
SELECT c.id FROM spv_rule_evaluation.customers c WHERE NOT EXISTS (SELECT 1 FROM spv_rule_evaluation.orders o WHERE o.customer_id = c.id)
```

Most a javasolt SQL 19.3%-kal rövidebb ideig futott: 13.935 → 11.246 ms.

## not-in-negative

Szabály: `NOT_IN_EXISTS_REWRITE`. A belső kulcs nullázható és tartalmaz NULL-t.

```sql
SELECT c.id FROM spv_rule_evaluation.customers c WHERE c.id NOT IN (SELECT o.customer_id FROM spv_rule_evaluation.nullable_orders o)
```

## left-anti-positive

Szabály: `LEFT_JOIN_ANTI_REWRITE`. A jobb oldali IS NULL egy garantáltan nem NULL kulcsot vizsgál.

```sql
SELECT c.id FROM spv_rule_evaluation.customers c LEFT JOIN spv_rule_evaluation.orders o ON o.customer_id = c.id WHERE o.id IS NULL
```

Javaslat:

```sql
SELECT c.id FROM spv_rule_evaluation.customers c WHERE NOT EXISTS (SELECT 1 FROM spv_rule_evaluation.orders o WHERE o.customer_id = c.id)
```

A mérések alapján nincs egyértelmű különbség: 11.805 → 10.747 ms. Érdemes újramérni.

## left-anti-negative

Szabály: `LEFT_JOIN_ANTI_REWRITE`. A jobb oldali IS NULL nullázható, nem kapcsolási oszlopra vonatkozik.

```sql
SELECT c.id FROM spv_rule_evaluation.customers c LEFT JOIN spv_rule_evaluation.orders o ON o.customer_id = c.id WHERE o.amount IS NULL
```

## distinct-key-positive

Szabály: `REDUNDANT_DISTINCT_REWRITE`. A teljes elsődleges kulcs szerepel a kimenetben.

```sql
SELECT DISTINCT c.id, c.name FROM spv_rule_evaluation.customers c
```

Javaslat:

```sql
SELECT c.id, c.name FROM spv_rule_evaluation.customers c
```

Most a javasolt SQL 69.3%-kal rövidebb ideig futott: 2.114 → 0.648 ms.

## distinct-key-negative

Szabály: `REDUNDANT_DISTINCT_REWRITE`. Az ismétlődő csoportkód nem egyedi kulcs.

```sql
SELECT DISTINCT c.cohort FROM spv_rule_evaluation.customers c
```

## row-number-positive

Szabály: `DISTINCT_ROW_NUMBER_REWRITE`. Ismétlődő csoportkódok DISTINCT-je; külön választható alternatíva.

```sql
SELECT DISTINCT c.cohort FROM spv_rule_evaluation.customers c
```

Javaslat (választható alternatíva):

```sql
WITH __spv_input(__spv_col_0) AS MATERIALIZED (SELECT c.cohort FROM spv_rule_evaluation.customers c), __spv_ranked AS (SELECT __spv_col_0, pg_catalog.row_number() OVER (PARTITION BY __spv_col_0) AS __spv_rn FROM __spv_input) SELECT __spv_col_0 AS cohort FROM __spv_ranked WHERE __spv_rn = 1
```

Most a javasolt SQL 102.1%-kal hosszabb ideig futott: 0.996 → 2.013 ms.

## row-number-negative

Szabály: `DISTINCT_ROW_NUMBER_REWRITE`. Változó értékű függvény; az alternatív átírás szándékosan kimarad.

```sql
SELECT DISTINCT random() AS sample FROM spv_rule_evaluation.customers c
```

A `report.json` megőrzi az öt mérési párt, az eredményellenőrzést és a valóban mért, mediánhoz legközelebbi terveket. A `setup.sql` az adatokat reprodukálja. A SQL-ek és tervek sémanevét az export olvashatóság céljából egységesíti; az éles mérés saját, később törölt sémában történt.
