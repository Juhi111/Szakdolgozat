-- PostgreSQL minták a függvény-/eljáráskereső kipróbálásához.
-- pgAdmin: a kívánt adatbázis Query Tool ablakában futtasd a teljes fájlt.
-- Létrejön a spv_routine_demo séma 100 ügyféllel és 5000 rendeléssel.
-- Újrafuttatható: a mintaadatok nem duplázódnak. Csak a mintasémában dolgozik.

BEGIN;
CREATE SCHEMA IF NOT EXISTS spv_routine_demo;

CREATE TABLE IF NOT EXISTS spv_routine_demo.customers (
    id integer PRIMARY KEY,
    name text NOT NULL
);
CREATE TABLE IF NOT EXISTS spv_routine_demo.orders (
    id integer PRIMARY KEY,
    customer_id integer NOT NULL REFERENCES spv_routine_demo.customers(id),
    ordered_at timestamp NOT NULL,
    amount numeric(12,2) NOT NULL,
    status text NOT NULL
);

INSERT INTO spv_routine_demo.customers (id, name)
SELECT i, 'Minta ügyfél ' || i FROM generate_series(1, 100) AS s(i)
ON CONFLICT (id) DO NOTHING;

INSERT INTO spv_routine_demo.orders (id, customer_id, ordered_at, amount, status)
SELECT i, 1 + (i - 1) % 100,
       timestamp '2024-01-01' + ((i * 17) % 730) * interval '1 day',
       (1000 + (i * 37) % 20000)::numeric / 100,
       CASE i % 3 WHEN 0 THEN 'paid' WHEN 1 THEN 'new' ELSE 'cancelled' END
FROM generate_series(1, 5000) AS s(i)
ON CONFLICT (id) DO NOTHING;

CREATE INDEX IF NOT EXISTS ix_demo_orders_customer ON spv_routine_demo.orders (customer_id);
CREATE INDEX IF NOT EXISTS ix_demo_orders_date ON spv_routine_demo.orders (ordered_at);

-- 1. SQL-függvény: egy ügyfél rendelései.
CREATE OR REPLACE FUNCTION spv_routine_demo.customer_orders(p_customer_id integer)
RETURNS TABLE (order_id integer, ordered_at timestamp, amount numeric, status text)
LANGUAGE sql STABLE
AS $body$
    SELECT o.id, o.ordered_at, o.amount, o.status
    FROM spv_routine_demo.orders AS o
    WHERE o.customer_id = p_customer_id
    ORDER BY o.ordered_at DESC, o.id;
$body$;

-- 2. Ugyanaz a név, más paraméterlista: külön találat lesz a keresőben.
CREATE OR REPLACE FUNCTION spv_routine_demo.customer_orders(p_customer_id integer, p_from_date date)
RETURNS TABLE (order_id integer, ordered_at timestamp, amount numeric, status text)
LANGUAGE sql STABLE
AS $body$
    SELECT o.id, o.ordered_at, o.amount, o.status
    FROM spv_routine_demo.orders AS o
    WHERE o.customer_id = p_customer_id
      AND o.ordered_at >= p_from_date
    ORDER BY o.ordered_at DESC, o.id;
$body$;

-- 3. PL/pgSQL-függvény: fizetett rendelések összege (találat nélkül 0).
CREATE OR REPLACE FUNCTION spv_routine_demo.customer_total(p_customer_id integer)
RETURNS numeric
LANGUAGE plpgsql STABLE
AS $body$
DECLARE
    v_total numeric;
BEGIN
    SELECT COALESCE(sum(o.amount), 0)
    INTO v_total
    FROM spv_routine_demo.orders AS o
    WHERE o.customer_id = p_customer_id
      AND o.status = 'paid';
    RETURN v_total;
END;
$body$;

-- 4. Szándékosan átírható feltételeket tartalmazó éves összesítés.
-- A SELECT külön elemzéséhez a p_year helyére írj például 2024-et.
CREATE OR REPLACE FUNCTION spv_routine_demo.yearly_summary(p_year integer)
RETURNS TABLE (customer_id integer, order_count bigint, total_amount numeric)
LANGUAGE sql STABLE
AS $body$
    SELECT o.customer_id, count(*) AS order_count, sum(o.amount) AS total_amount
    FROM spv_routine_demo.orders AS o
    WHERE EXTRACT(YEAR FROM o.ordered_at) = p_year
      AND o.amount + 50 > 200
      AND o.status IN ('paid', 'paid', 'new')
    GROUP BY o.customer_id
    HAVING o.customer_id > 1 AND count(*) > 2
    ORDER BY total_amount DESC, o.customer_id;
$body$;

-- 5. Tárolt eljárás: CALL-lal hívható, INOUT paramétereken ad vissza adatokat.
-- Csak olvas; a hívása nem módosítja a rendeléseket.
CREATE OR REPLACE PROCEDURE spv_routine_demo.customer_report(
    IN p_customer_id integer, INOUT p_order_count bigint, INOUT p_total numeric)
LANGUAGE plpgsql
AS $body$
BEGIN
    SELECT count(*), COALESCE(sum(o.amount), 0)
    INTO p_order_count, p_total
    FROM spv_routine_demo.orders AS o
    WHERE o.customer_id = p_customer_id;
END;
$body$;

ANALYZE spv_routine_demo.customers;
ANALYZE spv_routine_demo.orders;
COMMIT;

-- Telepítés ellenőrzése: 5 találat (4 függvény és 1 eljárás).
SELECT p.oid, n.nspname AS sema, p.proname AS nev,
       CASE p.prokind WHEN 'f' THEN 'Függvény' WHEN 'p' THEN 'Tárolt eljárás' END AS tipus,
       pg_get_function_identity_arguments(p.oid) AS parameterek
FROM pg_catalog.pg_proc AS p
JOIN pg_catalog.pg_namespace AS n ON n.oid = p.pronamespace
WHERE n.nspname = 'spv_routine_demo' AND p.prokind IN ('f', 'p')
ORDER BY nev, parameterek;

-- FUTTATÁSI PÉLDÁK (jelöld ki a kívánt utasítást a -- nélkül, vagy másold át):
-- SELECT * FROM spv_routine_demo.customer_orders(42);
-- SELECT * FROM spv_routine_demo.customer_orders(42, DATE '2025-01-01');
-- SELECT spv_routine_demo.customer_total(42);
-- SELECT * FROM spv_routine_demo.yearly_summary(2024);
-- CALL spv_routine_demo.customer_report(42, 0::bigint, 0::numeric);
--
-- Az alkalmazás keresőjében: séma = spv_routine_demo, név = üres vagy customer.
-- A teljes CREATE FUNCTION/PROCEDURE definíció helyett a törzs SELECT-jét
-- másold az SQL beillesztése fülre; a paramétereket cseréld konkrét értékekre.
