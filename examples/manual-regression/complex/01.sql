-- Ügyfélforgalom, több szűrés és HAVING
-- Vizsgálandó részek: Évtartomány, aritmetika, ismételt IN-elemek, csoportkulcs HAVING-ből WHERE-be.
SELECT o.customer_id, count(*) AS order_count,
       sum(o.amount) AS total_amount, max(o.ordered_at) AS latest_order
FROM spv_playground.orders AS o
WHERE EXTRACT(YEAR FROM o.ordered_at) = 2024
  AND o.amount + 50 > 200
  AND o.status IN ('paid', 'paid', 'new')
  AND o.customer_id IN (1, 1, 2, 3, 4, 5)
GROUP BY o.customer_id
HAVING o.customer_id > 1 AND count(*) > 2
ORDER BY total_amount DESC, o.customer_id;
