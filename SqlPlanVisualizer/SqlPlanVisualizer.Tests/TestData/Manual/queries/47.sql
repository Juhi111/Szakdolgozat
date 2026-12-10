-- 47. Korreláló kimeneti alkérdés
-- Mit figyelj: SubPlan loops és idő, SQL–terv kapcsolat.
SELECT c.id,(SELECT count(*) FROM spv_playground.orders o WHERE o.customer_id=c.id) AS n FROM spv_playground.customers c;
