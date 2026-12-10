-- 26. DISTINCT csoportosítással
-- Mit figyelj: GROUP BY és HAVING megmarad.
SELECT DISTINCT city,count(*) AS n FROM spv_playground.customers GROUP BY city HAVING count(*)>1 ORDER BY city;
