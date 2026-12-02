-- Ügyfelek létező rendelésekkel
-- Vizsgálandó részek: Logikai CASE, LIKE, OR-lista, COUNT–EXISTS, belső aritmetika és dátumcast.
SELECT c.id, c.name, c.city
FROM spv_playground.customers AS c
WHERE CASE WHEN c.active THEN 1 ELSE 0 END = 1
  AND c.city LIKE 'Budapest'
  AND (c.id = 4 OR c.id = 8 OR c.id = 12 OR c.id = 16)
  AND (SELECT count(*)
       FROM spv_playground.orders AS o
       WHERE o.customer_id = c.id
         AND o.amount + 10 > 100
         AND o.ordered_at::date >= DATE '2024-01-01') > 0
ORDER BY c.id;
