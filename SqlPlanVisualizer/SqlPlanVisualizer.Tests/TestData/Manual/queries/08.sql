-- 08. Hét
-- Mit figyelj: Hétfői hétkezdet.
SELECT id FROM spv_playground.orders WHERE date_trunc('week',ordered_at) = timestamp '2024-01-01';
