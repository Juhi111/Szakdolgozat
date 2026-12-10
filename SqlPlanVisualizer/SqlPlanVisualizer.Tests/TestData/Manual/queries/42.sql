-- 42. Teljes január
-- Mit figyelj: Hasonlítsd a BETWEEN példához: a 12002-es sor bekerül.
SELECT id,ordered_at FROM spv_playground.orders WHERE ordered_at >= timestamp '2024-01-01' AND ordered_at < timestamp '2024-02-01';
