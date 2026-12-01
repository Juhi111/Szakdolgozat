-- 59. LEFT JOIN kapcsolati szűrése
-- Mit figyelj: A pár nélküli ügyfelek megmaradnak; eltérő jelentés.
SELECT c.id,o.status FROM spv_playground.customers c LEFT JOIN spv_playground.orders o ON o.customer_id=c.id AND o.status='paid';
