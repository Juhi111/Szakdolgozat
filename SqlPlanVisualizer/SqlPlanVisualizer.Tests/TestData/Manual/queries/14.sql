-- 14. Fordított CASE
-- Mit figyelj: IS NOT TRUE; a NULL sorok is találatok.
SELECT id FROM spv_playground.customers WHERE CASE WHEN active THEN 0 ELSE 1 END = 1;
