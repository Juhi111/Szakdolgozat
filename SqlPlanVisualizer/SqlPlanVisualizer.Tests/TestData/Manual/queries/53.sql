-- 53. Beolvasás nagy hányadon
-- Mit figyelj: Seq Scan is lehet helyes választás; ne legyen önmagában hiba.
SELECT id FROM spv_playground.orders WHERE customer_id>10;
