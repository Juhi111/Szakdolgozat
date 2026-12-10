-- 19. DISTINCT JOIN után
-- Mit figyelj: EXISTS vizsgálata kulcsbizonyítékkal; külön rangsorolós alternatíva.
SELECT DISTINCT c.id,c.name FROM spv_playground.customers c JOIN spv_playground.orders o ON o.customer_id=c.id;
