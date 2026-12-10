-- 31. CTE-ben lévő aritmetika
-- Mit figyelj: A belső SELECT is átírható.
WITH q AS (SELECT id FROM spv_playground.orders WHERE amount+10>900) SELECT * FROM q;
