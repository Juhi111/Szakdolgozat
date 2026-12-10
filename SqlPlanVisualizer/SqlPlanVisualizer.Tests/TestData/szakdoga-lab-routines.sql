-- Elemzési minták a SqlPlanVisualizer tároltfüggvény-keresőjéhez.
-- pgAdmin: a kívánt adatbázis Query Tool ablakában futtasd a TELJES fájlt.
-- A szakdoga_lab sémában 4 SQL-függvényt és egy külön, 40000 soros mintatáblát hoz létre.
-- Újrafuttatható: a mintaadatok nem duplázódnak. Meglévő üzleti táblákat nem használ.
-- A spv_demo_ előtagú objektumnevek ehhez a példához vannak fenntartva.
-- Szándékosan egyszerűsíthető SQL-ek; a gyorsulás mértékét a mérés mutatja meg.

BEGIN;
CREATE SCHEMA IF NOT EXISTS szakdoga_lab;

CREATE TABLE IF NOT EXISTS szakdoga_lab.spv_demo_orders (
    id integer PRIMARY KEY,
    customer_id integer NOT NULL,
    ordered_at timestamp NOT NULL,
    amount numeric(12,2) NOT NULL,
    status text COLLATE "C" NOT NULL
);

INSERT INTO szakdoga_lab.spv_demo_orders (id, customer_id, ordered_at, amount, status)
SELECT i, 1 + (i - 1) % 200,
       timestamp '2024-01-01' + ((i * 17) % 730) * interval '1 day' + (i % 24) * interval '1 hour',
       (10000 + (i * 37) % 50000)::numeric / 100,
       CASE i % 3 WHEN 0 THEN 'paid' WHEN 1 THEN 'new' ELSE 'cancelled' END
FROM generate_series(1, 40000) AS s(i)
ON CONFLICT (id) DO NOTHING;

CREATE INDEX IF NOT EXISTS ix_spv_demo_orders_date ON szakdoga_lab.spv_demo_orders (ordered_at);
CREATE INDEX IF NOT EXISTS ix_spv_demo_orders_customer ON szakdoga_lab.spv_demo_orders (customer_id);
CREATE INDEX IF NOT EXISTS ix_spv_demo_orders_amount ON szakdoga_lab.spv_demo_orders (amount);

-- 1. Éves összesítés, paraméter nélkül: 5 átírási lépés.
-- Évkinyerés -> évhatárok; összeadás áthelyezése; két ismétlődő IN-lista;
-- csoportosító oszlop feltételének áthelyezése a HAVING-ből a WHERE-be.
CREATE OR REPLACE FUNCTION szakdoga_lab.spv_demo_yearly_summary()
RETURNS TABLE (customer_id integer, order_count bigint, total_amount numeric)
LANGUAGE sql STABLE
AS $body$
    SELECT o.customer_id, count(*) AS order_count, sum(o.amount) AS total_amount
    FROM szakdoga_lab.spv_demo_orders AS o
    WHERE EXTRACT(YEAR FROM o.ordered_at) = 2024
      AND o.amount + 50 > 200
      AND o.status IN ('paid', 'paid', 'new')
      AND o.customer_id IN (1, 1, 2, 3, 4, 5, 42, 42)
    GROUP BY o.customer_id
    HAVING o.customer_id > 1 AND count(*) > 2
    ORDER BY total_amount DESC, o.customer_id;
$body$;

-- 2. Napi rendelések: 3 átírási lépés.
-- Dátumra alakítás -> napkezdet/napvége; wildcard nélküli LIKE; kivonás áthelyezése.
-- A felületen p_day értéke: '2024-06-15' (az idézőjelekkel együtt).
CREATE OR REPLACE FUNCTION szakdoga_lab.spv_demo_daily_orders(p_day date)
RETURNS TABLE (order_id integer, customer_id integer, ordered_at timestamp, amount numeric, status text)
LANGUAGE sql STABLE
AS $body$
    SELECT o.id, o.customer_id, o.ordered_at, o.amount, o.status
    FROM szakdoga_lab.spv_demo_orders AS o
    WHERE CAST(o.ordered_at AS date) = p_day
      AND o.status LIKE 'paid'
      AND o.amount - 10 >= 90
    ORDER BY o.ordered_at, o.id;
$body$;

-- 3. Havi rendelések, paraméter nélkül: 3 átírási lépés.
-- date_trunc -> hónaphatárok; azonos oszlop OR feltételei -> IN; összeadás áthelyezése.
CREATE OR REPLACE FUNCTION szakdoga_lab.spv_demo_monthly_orders()
RETURNS TABLE (order_id integer, customer_id integer, ordered_at timestamp, amount numeric, status text)
LANGUAGE sql STABLE
AS $body$
    SELECT o.id, o.customer_id, o.ordered_at, o.amount, o.status
    FROM szakdoga_lab.spv_demo_orders AS o
    WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-06-01 00:00:00'
      AND (o.status = 'paid' OR o.status = 'new')
      AND o.amount + 50 > 200
    ORDER BY o.ordered_at, o.id;
$body$;

-- 4. Ügyfél fizetett rendelései: 2 átírási lépés.
-- Egyelemű IN -> egyenlőség; összeadás áthelyezése.
-- A felületen p_customer_id értéke: 42.
CREATE OR REPLACE FUNCTION szakdoga_lab.spv_demo_customer_orders(p_customer_id integer)
RETURNS TABLE (order_id integer, ordered_at timestamp, amount numeric, status text)
LANGUAGE sql STABLE
AS $body$
    SELECT o.id, o.ordered_at, o.amount, o.status
    FROM szakdoga_lab.spv_demo_orders AS o
    WHERE o.customer_id = p_customer_id
      AND o.status IN ('paid')
      AND o.amount + 20 >= 200
    ORDER BY o.ordered_at DESC, o.id;
$body$;

ANALYZE szakdoga_lab.spv_demo_orders;
COMMIT;

-- Telepítés ellenőrzése: a négy függvény neve és paraméterei.
SELECT p.proname AS nev, pg_get_function_identity_arguments(p.oid) AS parameterek
FROM pg_catalog.pg_proc AS p
JOIN pg_catalog.pg_namespace AS n ON n.oid = p.pronamespace
WHERE n.nspname = 'szakdoga_lab'
  AND p.proname IN ('spv_demo_yearly_summary', 'spv_demo_daily_orders',
                   'spv_demo_monthly_orders', 'spv_demo_customer_orders')
  AND p.prokind = 'f'
ORDER BY p.proname;

-- Közvetlen futtatási példák:
-- SELECT * FROM szakdoga_lab.spv_demo_yearly_summary();
-- SELECT * FROM szakdoga_lab.spv_demo_daily_orders(DATE '2024-06-15');
-- SELECT * FROM szakdoga_lab.spv_demo_monthly_orders();
-- SELECT * FROM szakdoga_lab.spv_demo_customer_orders(42);
--
-- SqlPlanVisualizer:
-- 1. Kapcsolódj ahhoz az adatbázishoz, ahol ezt a fájlt futtattad.
-- 2. Tárolt eljárás keresése: séma = szakdoga_lab, név = spv_demo_.
-- 3. Válassz függvényt; ha van paramétere, add meg a fenti tesztértéket.
-- 4. SQL-javaslatok készítése, majd az Eredmények fülön Ellenőrzés és mérés.
-- A program a függvény SELECT törzsét elemzi és méri a megadott értékekkel.
