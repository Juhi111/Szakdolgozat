-- A korábbi 00-setup.sql mintaadataival használható.

-- Ügyfélforgalom, több szűrés és HAVING
-- Vizsgálandó részek: Évtartomány, aritmetika, ismételt IN-elemek, csoportkulcs HAVING-ből WHERE-be.
SELECT o.customer_id, count(*) AS order_count,
       sum(o.amount) AS total_amount, max(o.ordered_at) AS latest_order
FROM spv_playground.orders AS o
WHERE EXTRACT(YEAR FROM o.ordered_at) = 2024
  AND o.amount + 50 > 200
  AND o.status IN ('paid', 'paid', 'new')
  AND o.customer_id IN (1, 1, 2, 3, 4, 5)
GROUP BY o.customer_id
HAVING o.customer_id > 1 AND count(*) > 2
ORDER BY total_amount DESC, o.customer_id;

-- Ügyfelek létező rendelésekkel
-- Vizsgálandó részek: Logikai CASE, LIKE, OR-lista, COUNT–EXISTS, belső aritmetika és dátumcast.
SELECT c.id, c.name, c.city
FROM spv_playground.customers AS c
WHERE CASE WHEN c.active THEN 1 ELSE 0 END = 1
  AND c.city LIKE 'Budapest'
  AND (c.id = 4 OR c.id = 8 OR c.id = 12 OR c.id = 16)
  AND (SELECT count(*)
       FROM spv_playground.orders AS o
       WHERE o.customer_id = c.id
         AND o.amount + 10 > 100
         AND o.ordered_at::date >= DATE '2024-01-01') > 0
ORDER BY c.id;

-- CTE-s havi kimutatás
-- Vizsgálandó részek: Fizikai táblákra mutató CTE-belső szűrések, HAVING, külső LIKE és CASE. A CTE kimenetére nem következtetünk automatikusan fizikai táblametaadatból.
WITH monthly_orders AS (
    SELECT o.id, o.customer_id, o.amount, o.ordered_at
    FROM spv_playground.orders AS o
    WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-01-01'
      AND o.amount - 20 >= 50
      AND o.status IN ('paid', 'new', 'new')
), customer_totals AS (
    SELECT customer_id, count(*) AS order_count, sum(amount) AS total
    FROM monthly_orders
    GROUP BY customer_id
    HAVING customer_id > 0 AND count(*) > 1
)
SELECT c.id, c.name, t.order_count, t.total
FROM spv_playground.customers AS c
JOIN customer_totals AS t ON t.customer_id = c.id
WHERE c.city LIKE 'Budapest'
  AND CASE WHEN c.active THEN 0 ELSE 1 END = 0
ORDER BY t.total DESC, c.id;

-- JOIN, DISTINCT és összetett szűrés
-- Vizsgálandó részek: Több lokális szűrési átírás és külön DISTINCT–ROW_NUMBER alternatíva. Az EXISTS-csere jobb oldali szűrés miatt korlátozott lehet.
SELECT DISTINCT c.id, c.name, c.city
FROM spv_playground.customers AS c
JOIN spv_playground.orders AS o ON o.customer_id = c.id
WHERE c.id IN (1, 2, 2, 3, 4, 4)
  AND o.amount + 25 > 125
  AND EXTRACT(YEAR FROM o.ordered_at) = 2024
  AND o.status LIKE 'paid'
ORDER BY c.id
LIMIT 20;

-- Két időszak UNION ALL-lal
-- Vizsgálandó részek: Mindkét ágban dátumtartomány, aritmetika és IN-egyszerűsítés; az UNION ALL megmarad.
SELECT o.id, o.customer_id, o.amount, 'január' AS period
FROM spv_playground.orders AS o
WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-01-01'
  AND o.amount + 10 > 90
  AND o.status IN ('paid', 'paid')
UNION ALL
SELECT o.id, o.customer_id, o.amount, 'február' AS period
FROM spv_playground.orders AS o
WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-02-01'
  AND o.amount - 10 > 90
  AND o.status IN ('new', 'new')
ORDER BY period, id;

-- Összetett OR és NOT feltételek
-- Vizsgálandó részek: OR/NOT alatt is egyszerűsíthető részek. A zárójelek és NULL-kezelés jelentése maradjon meg.
SELECT o.id, o.customer_id, o.amount, o.ordered_at, o.status
FROM spv_playground.orders AS o
WHERE (
    (o.amount + 10 > 900 AND o.status LIKE 'paid')
    OR (o.amount - 10 < 50 AND o.customer_id IN (1))
)
AND NOT (o.customer_id IN (2))
AND o.ordered_at::date <> DATE '2024-01-31'
ORDER BY o.customer_id, o.id;

-- Több korreláló rész egy SELECT-ben
-- Vizsgálandó részek: Belső szűrések és a WHERE-beli COUNT írható át. A kimeneti darabszám nem cserélhető EXISTS-re.
SELECT c.id, c.name,
       (SELECT count(*) FROM spv_playground.orders AS o
        WHERE o.customer_id = c.id AND o.amount + 50 > 300) AS large_orders,
       (SELECT sum(o.amount) FROM spv_playground.orders AS o
        WHERE o.customer_id = c.id
          AND EXTRACT(YEAR FROM o.ordered_at) = 2024) AS yearly_total
FROM spv_playground.customers AS c
WHERE c.id IN (1, 1, 2, 3, 4, 4, 5)
  AND (SELECT count(*) FROM spv_playground.orders AS o
       WHERE o.customer_id = c.id AND o.status LIKE 'paid') > 0
ORDER BY c.id;

-- Vegyes automatikus és kísérleti javaslatok
-- Vizsgálandó részek: Aritmetika, dátum és IN automatikusan vizsgálható. LOWER, kezdő % és DISTINCT elhagyása jelentést módosító kísérlet; ne várj eredményegyezést.
SELECT DISTINCT c.city, c.name
FROM spv_playground.customers AS c
JOIN spv_playground.orders AS o ON o.customer_id = c.id
WHERE lower(c.city) = 'budapest'
  AND c.email LIKE '%gmail.com'
  AND o.amount + 100 > 300
  AND o.ordered_at::date >= DATE '2024-01-01'
  AND o.customer_id IN (1, 1, 2, 3, 4, 8, 12, 12)
ORDER BY c.city, c.name;
