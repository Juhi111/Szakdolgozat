-- Egyszeri előkészítés külön tesztadatbázisban. Meglévő sémát nem töröl.
CREATE SCHEMA spv_extra_rules;
CREATE TABLE spv_extra_rules.customers(id bigint PRIMARY KEY, name text);
CREATE TABLE spv_extra_rules.orders(id bigint PRIMARY KEY, customer_id bigint, amount numeric);
INSERT INTO spv_extra_rules.customers VALUES(1,'Anna'),(2,'Béla'),(3,NULL);
INSERT INTO spv_extra_rules.orders VALUES(10,1,100),(11,1,NULL),(12,2,200),(13,NULL,50);

-- A következő SELECT-eket egyenként elemezd az alkalmazásban.
-- 1. CASE -> FILTER; NULL és üres bemenet jelentése megmarad.
SELECT sum(CASE WHEN o.customer_id = 1 THEN o.amount END) AS total
FROM spv_extra_rules.orders o;

-- 2. A név elhagyható a GROUP BY-ból: az id teljes elsődleges kulcs.
SELECT c.id, c.name, count(*)
FROM spv_extra_rules.customers c GROUP BY c.id, c.name;

-- 3. A COUNT nem használja a belső rendezést.
SELECT count(*) FROM (SELECT o.id FROM spv_extra_rules.orders o ORDER BY o.id) q;

-- 4. Egyedi és biztosan különböző sorok: UNION ALL.
SELECT id, name FROM spv_extra_rules.customers WHERE id = 1
UNION
SELECT id, name FROM spv_extra_rules.customers WHERE id = 2;

-- 5. Külön mérhető NOT MATERIALIZED alternatíva.
WITH x AS MATERIALIZED (SELECT id, customer_id FROM spv_extra_rules.orders)
SELECT id FROM x WHERE customer_id = 1;

-- 6. Külön mérhető előaggregálás; az aggregáló hívások változatlanok.
SELECT c.id, c.name, count(*), sum(o.amount), avg(o.amount)
FROM spv_extra_rules.customers c
JOIN spv_extra_rules.orders o ON o.customer_id = c.id
GROUP BY c.id, c.name;

-- 7. A két skalár összesítés egy közös csoportosításba kerülhet.
SELECT c.id,
       (SELECT count(*) FROM spv_extra_rules.orders o WHERE o.customer_id = c.id) AS orders,
       (SELECT avg(o.amount) FROM spv_extra_rules.orders o WHERE o.customer_id = c.id) AS average_amount
FROM spv_extra_rules.customers c;

-- Ellenpélda: ezt a CASE-t nem írjuk FILTER-re, mert ELSE 0 szerepel benne.
SELECT sum(CASE WHEN o.customer_id = 1 THEN o.amount ELSE 0 END)
FROM spv_extra_rules.orders o;

-- 8. COUNT(oszlop) -> EXISTS; a NULL amount nem számít találatnak.
SELECT c.id FROM spv_extra_rules.customers c
WHERE (SELECT count(o.amount) FROM spv_extra_rules.orders o WHERE o.customer_id=c.id)>0;

-- 9. A 0 helyettesítő érték sem lenne nagyobb 10-nél.
SELECT id,amount FROM spv_extra_rules.orders WHERE COALESCE(amount,0)>10;

-- 10. A teljes csoportkulcs a kimenetben van: DISTINCT fölösleges.
SELECT DISTINCT customer_id,count(*) FROM spv_extra_rules.orders GROUP BY customer_id;

-- 11. Az EXISTS számára a találat léte számít.
SELECT c.id FROM spv_extra_rules.customers c
WHERE EXISTS(SELECT DISTINCT o.id FROM spv_extra_rules.orders o
             WHERE o.customer_id=c.id ORDER BY o.id LIMIT 1);

-- 12. Csak a két IN-lista közös értékei jöhetnek szóba.
SELECT id FROM spv_extra_rules.orders
WHERE customer_id IN (1,2,3) AND customer_id IN (2,3,4);

-- 13. A WHERE kizárja a pár nélküli sorokat: INNER JOIN is elegendő.
SELECT c.id,o.id AS order_id,o.amount FROM spv_extra_rules.customers c
LEFT JOIN spv_extra_rules.orders o ON o.customer_id=c.id WHERE o.amount>0;

-- 14. Csak figyelmeztetés: COUNT a 0-t is megszámolja, nem csak a pozitív összegeket.
SELECT count(CASE WHEN amount>100 THEN 1 ELSE 0 END) FROM spv_extra_rules.orders;

-- 15. Csak figyelmeztetés: ha fontos a tömb/szöveg sorrendje, belső ORDER BY szükséges.
SELECT array_agg(id),string_agg(name, ',') FROM spv_extra_rules.customers;

-- 16. AND-os kizárások -> NOT IN; a többi feltétel megmarad.
SELECT id,customer_id FROM spv_extra_rules.orders
WHERE customer_id<>2 AND customer_id<>3 AND id>0;

-- 17. Az OR-os IN-listák uniója; ehhez aktuális típusmetaadat szükséges.
SELECT id FROM spv_extra_rules.orders
WHERE customer_id IN (1,2) OR customer_id IN (2,3);

-- 18. Az első rendezési előfordulás iránya és NULL-rendezése marad.
SELECT id,customer_id FROM spv_extra_rules.orders
ORDER BY customer_id DESC NULLS LAST, customer_id ASC NULLS FIRST, id;

-- 19. COUNT(1) -> COUNT(*); a FILTER változatlan.
SELECT count(1),count(1) FILTER(WHERE amount>100) FROM spv_extra_rules.orders;

-- 20. Csak figyelmeztetés: rendelés nélkül is 1 lehet a COUNT(*).
SELECT c.id,count(*) AS joined_rows,count(o.id) AS orders
FROM spv_extra_rules.customers c LEFT JOIN spv_extra_rules.orders o ON o.customer_id=c.id
GROUP BY c.id;

-- 21. Csak figyelmeztetés: 0 és 30, illetve az utólagos cast sem javítja a 0-t.
SELECT 3/10*100 AS integer_percent,3::numeric/10*100 AS numeric_percent,
       (3/10)::numeric*100 AS late_cast;
