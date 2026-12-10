-- 27. DISTINCT lapozással
-- Mit figyelj: Ugyanaz a rendezett oldalméret és oszlopnév.
SELECT DISTINCT city FROM spv_playground.customers ORDER BY city NULLS LAST LIMIT 2 OFFSET 1;
