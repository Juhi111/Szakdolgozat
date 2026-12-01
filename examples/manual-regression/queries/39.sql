-- 39. Nem illeszkedő hónaphatár
-- Mit figyelj: Ne alkalmazza a január elsejére szánt tartománycserét.
SELECT id FROM spv_playground.orders WHERE date_trunc('month',ordered_at)=timestamp '2024-01-15';
