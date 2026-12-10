-- 03. Dátumra alakítás
-- Mit figyelj: Félig nyitott napi tartomány; az esti sor is maradjon meg.
SELECT id FROM spv_playground.orders WHERE ordered_at::date = DATE '2024-01-31';
