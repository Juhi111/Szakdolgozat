SELECT e.id, e.customer_id, e.occurred_at
FROM evidence_rules_demo.events AS e
WHERE date_trunc('month', e.occurred_at) = TIMESTAMP '2024-02-01'
  AND e.id + 10 > 100
ORDER BY e.id;
