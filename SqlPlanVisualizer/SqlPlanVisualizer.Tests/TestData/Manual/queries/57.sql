-- 57. COUNT oszlop és csillag
-- Mit figyelj: COUNT(city) nem számolja a NULL-t.
SELECT count(*) AS all_rows,count(city) AS named_city FROM spv_playground.customers;
