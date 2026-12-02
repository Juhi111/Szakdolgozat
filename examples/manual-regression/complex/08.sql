-- Vegyes automatikus és kísérleti javaslatok
-- Vizsgálandó részek: Aritmetika, dátum és IN automatikusan vizsgálható. LOWER, kezdő % és DISTINCT elhagyása jelentést módosító kísérlet; ne várj eredményegyezést.
SELECT DISTINCT c.city, c.name
FROM spv_playground.customers AS c
JOIN spv_playground.orders AS o ON o.customer_id = c.id
WHERE lower(c.city) = 'budapest'
  AND c.email LIKE '%gmail.com'
  AND o.amount + 100 > 300
  AND o.ordered_at::date >= DATE '2024-01-01'
  AND o.customer_id IN (1, 1, 2, 3, 4, 8, 12, 12)
ORDER BY c.city, c.name;
