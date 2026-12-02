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
