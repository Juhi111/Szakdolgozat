-- 25. DISTINCT alkérdésből
-- Mit figyelj: Az UNION ALL és a külső DISTINCT külön szerepet kap.
SELECT DISTINCT q.city FROM (SELECT city FROM spv_playground.customers UNION ALL SELECT city FROM spv_playground.customers) q ORDER BY city;
