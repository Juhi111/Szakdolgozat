-- 30. Technikai névütközés
-- Mit figyelj: Az alias ne térítse el a rendezést.
SELECT DISTINCT city AS "__spv_col_1", name AS x FROM spv_playground.customers ORDER BY x,1 NULLS LAST;
