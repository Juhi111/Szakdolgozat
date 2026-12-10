-- 48. Index nélküli korreláció
-- Mit figyelj: Ismételt beolvasás és eldobott sorok; a terv választása adatfüggő.
SELECT c.id,(SELECT count(*) FROM spv_playground.events e WHERE e.customer_id=c.id) AS n FROM spv_playground.customers c;
