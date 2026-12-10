-- 02. Kivonás és OR
-- Mit figyelj: Mindkét ágban kereshető aritmetikai átírás.
SELECT id FROM spv_playground.orders WHERE amount - 20 >= 500 OR amount + 10 = 100;
