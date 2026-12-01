-- 05. Év kinyerése
-- Mit figyelj: Éves tartományra írható, típusalapú ellenőrzéssel.
SELECT id FROM spv_playground.orders WHERE EXTRACT(YEAR FROM ordered_at) = 2024;
