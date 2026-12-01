-- Futtasd egyszer pgAdmin/psql alatt, külön tesztadatbázisban.
-- Nem töröl és nem ír felül meglévő sémát. Ismételt futás szándékosan hibát ad.
BEGIN;
CREATE SCHEMA spv_playground;
CREATE TABLE spv_playground.customers (
 id integer PRIMARY KEY, name text, city text, email text, active boolean);
CREATE TABLE spv_playground.orders (
 id integer PRIMARY KEY, customer_id integer NOT NULL REFERENCES spv_playground.customers(id),
 amount numeric(12,2), ordered_at timestamp, status text);
CREATE TABLE spv_playground.events (
 id integer PRIMARY KEY, customer_id integer, happened_at timestamptz, label text);
INSERT INTO spv_playground.customers
SELECT i, CASE WHEN i % 17=0 THEN NULL ELSE 'Ügyfél ' || (i % 40) END,
 CASE i % 4 WHEN 0 THEN 'Budapest' WHEN 1 THEN 'BUDAPEST' WHEN 2 THEN 'Szeged' ELSE NULL END,
 'user' || i || CASE WHEN i % 3=0 THEN '@gmail.com' ELSE '@example.org' END,
 CASE WHEN i % 7=0 THEN NULL ELSE i % 2=0 END
FROM generate_series(1,500) i;
INSERT INTO spv_playground.orders
SELECT i, 1 + (i % 450), (i % 10000)::numeric / 10,
 timestamp '2023-01-01' + (i % 730) * interval '1 day' + (i % 24) * interval '1 hour',
 CASE i % 3 WHEN 0 THEN 'paid' WHEN 1 THEN 'new' ELSE NULL END
FROM generate_series(1,12000) i;
INSERT INTO spv_playground.orders VALUES
(12001,1,NULL,NULL,NULL),(12002,1,100,'2024-01-31 23:59:59','paid'),
(12003,1,100,'2024-02-01 00:00:00','paid'),(12004,2,100,'2024-01-01 00:00:00','new');
INSERT INTO spv_playground.events
SELECT i, CASE WHEN i % 13=0 THEN NULL ELSE 1+i%450 END,
 timestamptz '2024-01-01 00:00:00+00' + i * interval '1 hour', 'esemény ' || i
FROM generate_series(1,1000) i;
CREATE INDEX ix_orders_customer ON spv_playground.orders(customer_id);
CREATE INDEX ix_orders_time ON spv_playground.orders(ordered_at);
CREATE INDEX ix_customers_city ON spv_playground.customers(city);
CREATE INDEX ix_orders_paid ON spv_playground.orders(customer_id) WHERE status='paid';
ANALYZE spv_playground.customers;
ANALYZE spv_playground.orders;
ANALYZE spv_playground.events;
COMMIT;
