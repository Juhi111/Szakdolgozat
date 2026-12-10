-- 04. Dátum kizárása
-- Mit figyelj: A kizárt nap két oldalán lévő tartomány; NULL továbbra sem találat.
SELECT id FROM spv_playground.orders WHERE ordered_at::date <> DATE '2024-01-31';
