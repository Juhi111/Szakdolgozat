-- 17. HAVING csoportkulcson
-- Mit figyelj: Csak a csoportkulcs feltétele kerülhet WHERE-be.
SELECT customer_id,count(*) AS n FROM spv_playground.orders GROUP BY customer_id HAVING customer_id>400 AND count(*)>1;
