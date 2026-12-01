-- 36. Változó függvény
-- Mit figyelj: Ne ajánljon automatikus DISTINCT–ROW_NUMBER átírást.
SELECT DISTINCT random() AS r FROM spv_playground.customers LIMIT 10;
