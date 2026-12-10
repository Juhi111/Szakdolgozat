-- 06. Hónap eleje
-- Mit figyelj: Januári tartomány, nem minden év januárja.
SELECT id FROM spv_playground.orders WHERE date_trunc('month',ordered_at) = timestamp '2024-01-01';
