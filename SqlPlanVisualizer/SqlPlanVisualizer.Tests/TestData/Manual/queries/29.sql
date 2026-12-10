-- 29. DISTINCT ablakfüggvénnyel
-- Mit figyelj: Az eredeti ablakfüggvény is megmarad.
SELECT DISTINCT city,row_number() OVER (ORDER BY id) AS r FROM spv_playground.customers ORDER BY r LIMIT 10;
