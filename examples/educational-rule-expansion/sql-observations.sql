-- Offline SQL-elemzéshez: a tábláknak nem kell létezniük.
-- 1. Dátumos BETWEEN: ismeretlen oszloptípus mellett feltételes magyarázat.
SELECT id FROM events
WHERE created_at BETWEEN '2024-01-01' AND '2024-01-31';

-- 2. A pár nélküli ügyfeleket a WHERE kizárja.
SELECT c.id, o.status
FROM customers c LEFT JOIN orders o ON o.customer_id = c.id
WHERE o.status = 'paid';

-- 3. Nem határozzuk meg, melyik rendelést válassza a DISTINCT ON.
SELECT DISTINCT ON (customer_id) customer_id, id, created_at
FROM orders ORDER BY customer_id;

-- Ellenpéldák: ezekre az új szabályok nem jeleznek.
SELECT id FROM events
WHERE created_at::date BETWEEN '2024-01-01' AND '2024-01-31';

SELECT c.id, o.status
FROM customers c LEFT JOIN orders o ON o.customer_id = c.id AND o.status = 'paid';

SELECT DISTINCT ON (customer_id) customer_id, id, created_at
FROM orders ORDER BY customer_id, created_at DESC, id;
