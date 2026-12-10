-- 22. DISTINCT ismétlődő értékekkel
-- Mit figyelj: ROW_NUMBER alternatíva: NULL egyszer szerepel.
SELECT DISTINCT city FROM spv_playground.customers ORDER BY city NULLS LAST;
