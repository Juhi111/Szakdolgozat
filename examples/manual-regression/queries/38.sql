-- 38. CTE azonos nevű fizikai táblával
-- Mit figyelj: A fizikai customers kulcsa itt nem bizonyít egyediséget.
WITH customers AS (SELECT 1 AS id UNION ALL SELECT 1) SELECT DISTINCT id FROM customers;
