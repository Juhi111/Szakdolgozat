CREATE SCHEMA spv_rule_evaluation;
CREATE TABLE spv_rule_evaluation.customers (
    id bigint PRIMARY KEY,
    cohort integer NOT NULL,
    name text NOT NULL
);
CREATE TABLE spv_rule_evaluation.orders (
    id bigint PRIMARY KEY,
    customer_id bigint NOT NULL,
    ordered_at timestamp NOT NULL,
    amount numeric(12, 2)
);
CREATE TABLE spv_rule_evaluation.nullable_orders (
    id bigint PRIMARY KEY,
    customer_id bigint
);
INSERT INTO spv_rule_evaluation.customers
SELECT g, g % 10, 'Név ' || g % 10 FROM generate_series(1, 5000) AS g;
INSERT INTO spv_rule_evaluation.orders
SELECT g, (g - 1) % 4000 + 1,
       TIMESTAMP '2024-01-01' + ((g - 1) % 365) * INTERVAL '1 day'
       + ((g - 1) % 86400) * INTERVAL '1 second',
       CASE WHEN g % 1000 = 167 THEN NULL ELSE (g % 1000)::numeric / 10 END
FROM generate_series(1, 50000) AS g;
INSERT INTO spv_rule_evaluation.nullable_orders
SELECT id, customer_id FROM spv_rule_evaluation.orders;
INSERT INTO spv_rule_evaluation.nullable_orders VALUES (50001, NULL);
CREATE INDEX orders_customer_id ON spv_rule_evaluation.orders(customer_id);
CREATE INDEX orders_ordered_at ON spv_rule_evaluation.orders(ordered_at);
ANALYZE spv_rule_evaluation.customers;
ANALYZE spv_rule_evaluation.orders;
ANALYZE spv_rule_evaluation.nullable_orders;
