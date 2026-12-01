-- 32. UNION-ágak
-- Mit figyelj: Mindkét SELECT-blokk felismerhető.
SELECT id FROM spv_playground.customers WHERE id IN (1) UNION ALL SELECT id FROM spv_playground.customers WHERE id IN (2);
