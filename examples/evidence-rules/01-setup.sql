-- Csak külön tesztadatbázisban futtasd. A script új sémát hoz létre;
-- meglévő séma esetén megáll. Az alkalmazás nem futtatja automatikusan.
CREATE SCHEMA evidence_rules_demo;
CREATE TABLE evidence_rules_demo.customers (id integer PRIMARY KEY);
CREATE TABLE evidence_rules_demo.events (
    id integer PRIMARY KEY,
    customer_id integer REFERENCES evidence_rules_demo.customers(id),
    occurred_at timestamp
);
INSERT INTO evidence_rules_demo.customers SELECT generate_series(1, 200);
INSERT INTO evidence_rules_demo.events
SELECT i, 1 + i % 200, TIMESTAMP '2024-01-01' + i * INTERVAL '1 hour'
FROM generate_series(1, 2000) AS i;
INSERT INTO evidence_rules_demo.events VALUES
    (2001, 1, NULL),
    (2002, 1, TIMESTAMP '2024-02-29 23:59:59.999999'),
    (2003, 1, TIMESTAMP '2024-03-01 00:00:00');
ANALYZE evidence_rules_demo.customers;
ANALYZE evidence_rules_demo.events;
