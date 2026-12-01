-- 23. DISTINCT kifejezéssel
-- Mit figyelj: A kifejezés eredményén történjen az egyedivé tétel.
SELECT DISTINCT lower(city) AS city_key FROM spv_playground.customers ORDER BY city_key;
