SELECT c.id,
       (SELECT count(*)
        FROM evidence_rules_demo.events AS e
        WHERE e.customer_id = c.id) AS event_count
FROM evidence_rules_demo.customers AS c;
