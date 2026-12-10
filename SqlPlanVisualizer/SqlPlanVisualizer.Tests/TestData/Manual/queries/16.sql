-- 16. Hiány vizsgálata COUNT-tal
-- Mit figyelj: NOT EXISTS lehetőség.
SELECT c.id FROM spv_playground.customers c WHERE (SELECT count(*) FROM spv_playground.orders o WHERE o.customer_id=c.id)=0;
