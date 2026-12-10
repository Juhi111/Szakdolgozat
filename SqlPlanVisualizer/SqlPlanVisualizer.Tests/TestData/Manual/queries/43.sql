-- 43. Kisbetűs keresés
-- Mit figyelj: Kísérleti elhagyása megváltoztatja az eredményt.
SELECT id FROM spv_playground.customers WHERE lower(city)='budapest';
