-- 24. DISTINCT CTE-ből
-- Mit figyelj: Meglévő CTE megőrzése.
WITH q AS (SELECT city FROM spv_playground.customers) SELECT DISTINCT city FROM q ORDER BY city;
