-- 41. BETWEEN nap végén
-- Mit figyelj: A 12002-es esti sor kimarad. Szándékot kell tisztázni.
SELECT id,ordered_at FROM spv_playground.orders WHERE ordered_at BETWEEN timestamp '2024-01-01' AND timestamp '2024-01-31';
