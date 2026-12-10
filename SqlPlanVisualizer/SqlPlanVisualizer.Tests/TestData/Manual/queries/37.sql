-- 37. Nullable NOT IN
-- Mit figyelj: A belső NULL miatt az eredmény üres; nem cserélhető vakon NOT EXISTS-re.
SELECT c.id FROM spv_playground.customers c WHERE c.id NOT IN (SELECT e.customer_id FROM spv_playground.events e);
