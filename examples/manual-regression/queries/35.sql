-- 35. DISTINCT ON
-- Mit figyelj: Nem közönséges DISTINCT; ne készüljön általános ROW_NUMBER-csere.
SELECT DISTINCT ON (city) city,name FROM spv_playground.customers ORDER BY city,id;
