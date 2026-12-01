-- 20. Bal oldali összekapcsolásból hiány
-- Mit figyelj: NOT EXISTS, a bal oldali feltétel megmarad.
SELECT c.id FROM spv_playground.customers c LEFT JOIN spv_playground.orders o ON c.id=o.customer_id WHERE o.id IS NULL AND c.id>400;
