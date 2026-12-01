-- 13. Logikai CASE
-- Mit figyelj: IS TRUE; a NULL ág ne változzon.
SELECT id FROM spv_playground.customers WHERE CASE WHEN active THEN 1 ELSE 0 END = 1;
