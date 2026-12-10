-- 18. DISTINCT elsődleges kulcson
-- Mit figyelj: Metaadat alapján felesleges DISTINCT; külön ROW_NUMBER-alternatíva is lehet.
SELECT DISTINCT c.id,c.name FROM spv_playground.customers c;
