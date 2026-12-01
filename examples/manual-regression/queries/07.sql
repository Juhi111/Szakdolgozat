-- 07. Negyedév
-- Mit figyelj: Illeszkedő negyedévhatár.
SELECT id FROM spv_playground.orders WHERE date_trunc('quarter',ordered_at) >= timestamp '2024-04-01';
