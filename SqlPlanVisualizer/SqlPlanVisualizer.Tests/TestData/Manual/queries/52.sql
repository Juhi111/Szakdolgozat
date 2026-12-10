-- 52. Materializált CTE
-- Mit figyelj: CTE Scan és külső szűrés, PostgreSQL 12+.
WITH q AS MATERIALIZED (SELECT * FROM spv_playground.orders) SELECT id FROM q WHERE customer_id=1;
