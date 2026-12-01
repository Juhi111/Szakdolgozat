-- 15. COUNT helyett létezés
-- Mit figyelj: EXISTS lehetőség; a darabszám nem része a kimenetnek.
SELECT c.id FROM spv_playground.customers c WHERE (SELECT count(*) FROM spv_playground.orders o WHERE o.customer_id=c.id)>0;
