CREATE SCHEMA __SCHEMA__;
CREATE TABLE __SCHEMA__.customers (
    id bigint PRIMARY KEY,
    cohort integer NOT NULL,
    name text NOT NULL
);
CREATE TABLE __SCHEMA__.orders (
    id bigint PRIMARY KEY,
    customer_id bigint NOT NULL,
    ordered_at timestamp NOT NULL,
    amount numeric(12, 2)
);
CREATE TABLE __SCHEMA__.nullable_orders (
    id bigint PRIMARY KEY,
    customer_id bigint
);
INSERT INTO __SCHEMA__.customers
SELECT g, g % 10, 'Név ' || g % 10 FROM generate_series(1, 5000) AS g;
INSERT INTO __SCHEMA__.orders
SELECT g, (g - 1) % 4000 + 1,
       TIMESTAMP '2024-01-01' + ((g - 1) % 365) * INTERVAL '1 day'
       + ((g - 1) % 86400) * INTERVAL '1 second',
       CASE WHEN g % 1000 = 167 THEN NULL ELSE (g % 1000)::numeric / 10 END
FROM generate_series(1, 50000) AS g;
INSERT INTO __SCHEMA__.nullable_orders
SELECT id, customer_id FROM __SCHEMA__.orders;
INSERT INTO __SCHEMA__.nullable_orders VALUES (50001, NULL);
CREATE INDEX orders_customer_id ON __SCHEMA__.orders(customer_id);
CREATE INDEX orders_ordered_at ON __SCHEMA__.orders(ordered_at);
ANALYZE __SCHEMA__.customers;
ANALYZE __SCHEMA__.orders;
ANALYZE __SCHEMA__.nullable_orders;
