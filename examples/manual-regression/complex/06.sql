-- Összetett OR és NOT feltételek
-- Vizsgálandó részek: OR/NOT alatt is egyszerűsíthető részek. A zárójelek és NULL-kezelés jelentése maradjon meg.
SELECT o.id, o.customer_id, o.amount, o.ordered_at, o.status
FROM spv_playground.orders AS o
WHERE (
    (o.amount + 10 > 900 AND o.status LIKE 'paid')
    OR (o.amount - 10 < 50 AND o.customer_id IN (1))
)
AND NOT (o.customer_id IN (2))
AND o.ordered_at::date <> DATE '2024-01-31'
ORDER BY o.customer_id, o.id;
