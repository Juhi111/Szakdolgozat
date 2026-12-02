-- CTE-s havi kimutatás
-- Vizsgálandó részek: Fizikai táblákra mutató CTE-belső szűrések, HAVING, külső LIKE és CASE. A CTE kimenetére nem következtetünk automatikusan fizikai táblametaadatból.
WITH monthly_orders AS (
    SELECT o.id, o.customer_id, o.amount, o.ordered_at
    FROM spv_playground.orders AS o
    WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-01-01'
      AND o.amount - 20 >= 50
      AND o.status IN ('paid', 'new', 'new')
), customer_totals AS (
    SELECT customer_id, count(*) AS order_count, sum(amount) AS total
    FROM monthly_orders
    GROUP BY customer_id
    HAVING customer_id > 0 AND count(*) > 1
)
SELECT c.id, c.name, t.order_count, t.total
FROM spv_playground.customers AS c
JOIN customer_totals AS t ON t.customer_id = c.id
WHERE c.city LIKE 'Budapest'
  AND CASE WHEN c.active THEN 0 ELSE 1 END = 0
ORDER BY t.total DESC, c.id;
