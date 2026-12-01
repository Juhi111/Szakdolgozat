-- 01. Összeadás a feltételben
-- Mit figyelj: A konstans áthelyezhető; az eredménysorok egyezzenek.
SELECT id, amount FROM spv_playground.orders WHERE amount + 50 > 200;
