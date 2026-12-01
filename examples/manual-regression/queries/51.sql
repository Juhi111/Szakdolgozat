-- 51. Aggregálás
-- Mit figyelj: Aggregate és Sort, befoglaló idők nem összeadhatók.
SELECT customer_id,sum(amount) AS total FROM spv_playground.orders GROUP BY customer_id ORDER BY total DESC;
