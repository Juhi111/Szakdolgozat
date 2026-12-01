-- 55. NULL különbözőség
-- Mit figyelj: A NULL városok kimaradnak.
SELECT id FROM spv_playground.customers WHERE city <> 'Budapest';
