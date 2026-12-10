-- 56. NULL is különböző
-- Mit figyelj: A NULL városok is bekerülnek; nem automatikusan egyenértékű csere.
SELECT id FROM spv_playground.customers WHERE city IS DISTINCT FROM 'Budapest';
