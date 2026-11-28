SELECT c.id AS customer_id, e.id AS event_id
FROM evidence_rules_demo.customers AS c
JOIN evidence_rules_demo.events AS e
  ON c.id + e.customer_id = 201;
