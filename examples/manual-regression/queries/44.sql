-- 44. Részszöveg keresés
-- Mit figyelj: A kezdő % eltávolítása más keresést jelent.
SELECT id FROM spv_playground.customers WHERE email LIKE '%gmail.com';
