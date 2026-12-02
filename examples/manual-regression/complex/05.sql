-- Két időszak UNION ALL-lal
-- Vizsgálandó részek: Mindkét ágban dátumtartomány, aritmetika és IN-egyszerűsítés; az UNION ALL megmarad.
SELECT o.id, o.customer_id, o.amount, 'január' AS period
FROM spv_playground.orders AS o
WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-01-01'
  AND o.amount + 10 > 90
  AND o.status IN ('paid', 'paid')
UNION ALL
SELECT o.id, o.customer_id, o.amount, 'február' AS period
FROM spv_playground.orders AS o
WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-02-01'
  AND o.amount - 10 > 90
  AND o.status IN ('new', 'new')
ORDER BY period, id;
