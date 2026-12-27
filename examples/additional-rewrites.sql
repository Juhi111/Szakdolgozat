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
