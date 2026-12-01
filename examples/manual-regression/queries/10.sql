-- 10. Ismételt IN-elemek
-- Mit figyelj: Duplikált konstansok kiszűrése.
SELECT id FROM spv_playground.customers WHERE id IN (1,1,2,3,3);
