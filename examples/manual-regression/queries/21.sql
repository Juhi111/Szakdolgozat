-- 21. NOT IN nem NULL kulcsokkal
-- Mit figyelj: NOT NULL metaadatok alapján NOT EXISTS lehetséges.
SELECT c.id FROM spv_playground.customers c WHERE c.id NOT IN (SELECT o.customer_id FROM spv_playground.orders o) ORDER BY c.id;
