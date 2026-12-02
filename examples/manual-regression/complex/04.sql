-- JOIN, DISTINCT és összetett szűrés
-- Vizsgálandó részek: Több lokális szűrési átírás és külön DISTINCT–ROW_NUMBER alternatíva. Az EXISTS-csere jobb oldali szűrés miatt korlátozott lehet.
SELECT DISTINCT c.id, c.name, c.city
FROM spv_playground.customers AS c
JOIN spv_playground.orders AS o ON o.customer_id = c.id
WHERE c.id IN (1, 2, 2, 3, 4, 4)
  AND o.amount + 25 > 125
  AND EXTRACT(YEAR FROM o.ordered_at) = 2024
  AND o.status LIKE 'paid'
ORDER BY c.id
LIMIT 20;
