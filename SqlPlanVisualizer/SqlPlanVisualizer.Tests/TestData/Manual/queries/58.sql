-- 58. LEFT JOIN utólagos szűrése
-- Mit figyelj: A pár nélküli ügyfelek eltűnnek.
SELECT c.id,o.status FROM spv_playground.customers c LEFT JOIN spv_playground.orders o ON o.customer_id=c.id WHERE o.status='paid';
