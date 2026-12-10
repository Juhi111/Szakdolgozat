-- 54. Részleges index feltétele
-- Mit figyelj: A részleges index választható; használata nem garantált.
SELECT id FROM spv_playground.orders WHERE customer_id=1 AND status='paid';
