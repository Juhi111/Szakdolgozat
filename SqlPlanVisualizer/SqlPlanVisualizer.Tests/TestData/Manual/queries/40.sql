-- 40. Időzónás oszlop
-- Mit figyelj: A munkamenet időzónája számít; egyszerű timestamp-szabály ne írja át.
SELECT id FROM spv_playground.events WHERE date_trunc('day',happened_at)=timestamptz '2024-01-01 00:00:00+00';
