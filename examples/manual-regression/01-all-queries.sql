-- Előfeltétel: 00-setup.sql egyszer már lefutott. Csak SELECT utasítások.

-- 01. Összeadás a feltételben
-- Mit figyelj: A konstans áthelyezhető; az eredménysorok egyezzenek.
SELECT id, amount FROM spv_playground.orders WHERE amount + 50 > 200;

-- 02. Kivonás és OR
-- Mit figyelj: Mindkét ágban kereshető aritmetikai átírás.
SELECT id FROM spv_playground.orders WHERE amount - 20 >= 500 OR amount + 10 = 100;

-- 03. Dátumra alakítás
-- Mit figyelj: Félig nyitott napi tartomány; az esti sor is maradjon meg.
SELECT id FROM spv_playground.orders WHERE ordered_at::date = DATE '2024-01-31';

-- 04. Dátum kizárása
-- Mit figyelj: A kizárt nap két oldalán lévő tartomány; NULL továbbra sem találat.
SELECT id FROM spv_playground.orders WHERE ordered_at::date <> DATE '2024-01-31';

-- 05. Év kinyerése
-- Mit figyelj: Éves tartományra írható, típusalapú ellenőrzéssel.
SELECT id FROM spv_playground.orders WHERE EXTRACT(YEAR FROM ordered_at) = 2024;

-- 06. Hónap eleje
-- Mit figyelj: Januári tartomány, nem minden év januárja.
SELECT id FROM spv_playground.orders WHERE date_trunc('month',ordered_at) = timestamp '2024-01-01';

-- 07. Negyedév
-- Mit figyelj: Illeszkedő negyedévhatár.
SELECT id FROM spv_playground.orders WHERE date_trunc('quarter',ordered_at) >= timestamp '2024-04-01';

-- 08. Hét
-- Mit figyelj: Hétfői hétkezdet.
SELECT id FROM spv_playground.orders WHERE date_trunc('week',ordered_at) = timestamp '2024-01-01';

-- 09. Egyelemű IN
-- Mit figyelj: Egyszerű egyenlőség.
SELECT id FROM spv_playground.customers WHERE id IN (12);

-- 10. Ismételt IN-elemek
-- Mit figyelj: Duplikált konstansok kiszűrése.
SELECT id FROM spv_playground.customers WHERE id IN (1,1,2,3,3);

-- 11. OR azonos oszlopon
-- Mit figyelj: IN-lista lehet belőle.
SELECT id FROM spv_playground.customers WHERE 1=id OR id=2 OR id=3;

-- 12. LIKE helyettesítő nélkül
-- Mit figyelj: Típus és kolláció mellett egyenlőségre egyszerűsíthető.
SELECT id FROM spv_playground.customers WHERE city LIKE 'Budapest';

-- 13. Logikai CASE
-- Mit figyelj: IS TRUE; a NULL ág ne változzon.
SELECT id FROM spv_playground.customers WHERE CASE WHEN active THEN 1 ELSE 0 END = 1;

-- 14. Fordított CASE
-- Mit figyelj: IS NOT TRUE; a NULL sorok is találatok.
SELECT id FROM spv_playground.customers WHERE CASE WHEN active THEN 0 ELSE 1 END = 1;

-- 15. COUNT helyett létezés
-- Mit figyelj: EXISTS lehetőség; a darabszám nem része a kimenetnek.
SELECT c.id FROM spv_playground.customers c WHERE (SELECT count(*) FROM spv_playground.orders o WHERE o.customer_id=c.id)>0;

-- 16. Hiány vizsgálata COUNT-tal
-- Mit figyelj: NOT EXISTS lehetőség.
SELECT c.id FROM spv_playground.customers c WHERE (SELECT count(*) FROM spv_playground.orders o WHERE o.customer_id=c.id)=0;

-- 17. HAVING csoportkulcson
-- Mit figyelj: Csak a csoportkulcs feltétele kerülhet WHERE-be.
SELECT customer_id,count(*) AS n FROM spv_playground.orders GROUP BY customer_id HAVING customer_id>400 AND count(*)>1;

-- 18. DISTINCT elsődleges kulcson
-- Mit figyelj: Metaadat alapján felesleges DISTINCT; külön ROW_NUMBER-alternatíva is lehet.
SELECT DISTINCT c.id,c.name FROM spv_playground.customers c;

-- 19. DISTINCT JOIN után
-- Mit figyelj: EXISTS vizsgálata kulcsbizonyítékkal; külön rangsorolós alternatíva.
SELECT DISTINCT c.id,c.name FROM spv_playground.customers c JOIN spv_playground.orders o ON o.customer_id=c.id;

-- 20. Bal oldali összekapcsolásból hiány
-- Mit figyelj: NOT EXISTS, a bal oldali feltétel megmarad.
SELECT c.id FROM spv_playground.customers c LEFT JOIN spv_playground.orders o ON c.id=o.customer_id WHERE o.id IS NULL AND c.id>400;

-- 21. NOT IN nem NULL kulcsokkal
-- Mit figyelj: NOT NULL metaadatok alapján NOT EXISTS lehetséges.
SELECT c.id FROM spv_playground.customers c WHERE c.id NOT IN (SELECT o.customer_id FROM spv_playground.orders o) ORDER BY c.id;

-- 22. DISTINCT ismétlődő értékekkel
-- Mit figyelj: ROW_NUMBER alternatíva: NULL egyszer szerepel.
SELECT DISTINCT city FROM spv_playground.customers ORDER BY city NULLS LAST;

-- 23. DISTINCT kifejezéssel
-- Mit figyelj: A kifejezés eredményén történjen az egyedivé tétel.
SELECT DISTINCT lower(city) AS city_key FROM spv_playground.customers ORDER BY city_key;

-- 24. DISTINCT CTE-ből
-- Mit figyelj: Meglévő CTE megőrzése.
WITH q AS (SELECT city FROM spv_playground.customers) SELECT DISTINCT city FROM q ORDER BY city;

-- 25. DISTINCT alkérdésből
-- Mit figyelj: Az UNION ALL és a külső DISTINCT külön szerepet kap.
SELECT DISTINCT q.city FROM (SELECT city FROM spv_playground.customers UNION ALL SELECT city FROM spv_playground.customers) q ORDER BY city;

-- 26. DISTINCT csoportosítással
-- Mit figyelj: GROUP BY és HAVING megmarad.
SELECT DISTINCT city,count(*) AS n FROM spv_playground.customers GROUP BY city HAVING count(*)>1 ORDER BY city;

-- 27. DISTINCT lapozással
-- Mit figyelj: Ugyanaz a rendezett oldalméret és oszlopnév.
SELECT DISTINCT city FROM spv_playground.customers ORDER BY city NULLS LAST LIMIT 2 OFFSET 1;

-- 28. DISTINCT csillaggal
-- Mit figyelj: A csillag kibontásához teljes oszlopmetaadat kell.
SELECT DISTINCT c.* FROM spv_playground.customers c ORDER BY c.id;

-- 29. DISTINCT ablakfüggvénnyel
-- Mit figyelj: Az eredeti ablakfüggvény is megmarad.
SELECT DISTINCT city,row_number() OVER (ORDER BY id) AS r FROM spv_playground.customers ORDER BY r LIMIT 10;

-- 30. Technikai névütközés
-- Mit figyelj: Az alias ne térítse el a rendezést.
SELECT DISTINCT city AS "__spv_col_1", name AS x FROM spv_playground.customers ORDER BY x,1 NULLS LAST;

-- 31. CTE-ben lévő aritmetika
-- Mit figyelj: A belső SELECT is átírható.
WITH q AS (SELECT id FROM spv_playground.orders WHERE amount+10>900) SELECT * FROM q;

-- 32. UNION-ágak
-- Mit figyelj: Mindkét SELECT-blokk felismerhető.
SELECT id FROM spv_playground.customers WHERE id IN (1) UNION ALL SELECT id FROM spv_playground.customers WHERE id IN (2);

-- 33. NOT alatti feltétel
-- Mit figyelj: Az egyszerűsítés ne fordítsa meg a logikát.
SELECT id FROM spv_playground.customers WHERE NOT (id IN (1));

-- 34. Üres eredmény
-- Mit figyelj: 0 sor nem bizonyít általános egyenértékűséget.
SELECT DISTINCT city FROM spv_playground.customers WHERE false;

-- 35. DISTINCT ON
-- Mit figyelj: Nem közönséges DISTINCT; ne készüljön általános ROW_NUMBER-csere.
SELECT DISTINCT ON (city) city,name FROM spv_playground.customers ORDER BY city,id;

-- 36. Változó függvény
-- Mit figyelj: Ne ajánljon automatikus DISTINCT–ROW_NUMBER átírást.
SELECT DISTINCT random() AS r FROM spv_playground.customers LIMIT 10;

-- 37. Nullable NOT IN
-- Mit figyelj: A belső NULL miatt az eredmény üres; nem cserélhető vakon NOT EXISTS-re.
SELECT c.id FROM spv_playground.customers c WHERE c.id NOT IN (SELECT e.customer_id FROM spv_playground.events e);

-- 38. CTE azonos nevű fizikai táblával
-- Mit figyelj: A fizikai customers kulcsa itt nem bizonyít egyediséget.
WITH customers AS (SELECT 1 AS id UNION ALL SELECT 1) SELECT DISTINCT id FROM customers;

-- 39. Nem illeszkedő hónaphatár
-- Mit figyelj: Ne alkalmazza a január elsejére szánt tartománycserét.
SELECT id FROM spv_playground.orders WHERE date_trunc('month',ordered_at)=timestamp '2024-01-15';

-- 40. Időzónás oszlop
-- Mit figyelj: A munkamenet időzónája számít; egyszerű timestamp-szabály ne írja át.
SELECT id FROM spv_playground.events WHERE date_trunc('day',happened_at)=timestamptz '2024-01-01 00:00:00+00';

-- 41. BETWEEN nap végén
-- Mit figyelj: A 12002-es esti sor kimarad. Szándékot kell tisztázni.
SELECT id,ordered_at FROM spv_playground.orders WHERE ordered_at BETWEEN timestamp '2024-01-01' AND timestamp '2024-01-31';

-- 42. Teljes január
-- Mit figyelj: Hasonlítsd a BETWEEN példához: a 12002-es sor bekerül.
SELECT id,ordered_at FROM spv_playground.orders WHERE ordered_at >= timestamp '2024-01-01' AND ordered_at < timestamp '2024-02-01';

-- 43. Kisbetűs keresés
-- Mit figyelj: Kísérleti elhagyása megváltoztatja az eredményt.
SELECT id FROM spv_playground.customers WHERE lower(city)='budapest';

-- 44. Részszöveg keresés
-- Mit figyelj: A kezdő % eltávolítása más keresést jelent.
SELECT id FROM spv_playground.customers WHERE email LIKE '%gmail.com';

-- 45. Minden oszlop
-- Mit figyelj: A megadott oszlopokra szűkítés kimeneti szerkezetet változtat.
SELECT * FROM spv_playground.customers WHERE id<10;

-- 46. DISTINCT elhagyása
-- Mit figyelj: A kísérleti elhagyás után ismétlődő sorok várhatók.
SELECT DISTINCT city FROM spv_playground.customers;

-- 47. Korreláló kimeneti alkérdés
-- Mit figyelj: SubPlan loops és idő, SQL–terv kapcsolat.
SELECT c.id,(SELECT count(*) FROM spv_playground.orders o WHERE o.customer_id=c.id) AS n FROM spv_playground.customers c;

-- 48. Index nélküli korreláció
-- Mit figyelj: Ismételt beolvasás és eldobott sorok; a terv választása adatfüggő.
SELECT c.id,(SELECT count(*) FROM spv_playground.events e WHERE e.customer_id=c.id) AS n FROM spv_playground.customers c;

-- 49. Rendezés
-- Mit figyelj: Sort vagy más választott stratégia, top-N lehetőség.
SELECT id,amount FROM spv_playground.orders ORDER BY amount DESC LIMIT 20;

-- 50. Nagyobb rendezett kimenet
-- Mit figyelj: Hasonlítsd a LIMIT-es tervhez; kis adaton nem feltétlenül használ lemezt.
SELECT id,amount FROM spv_playground.orders ORDER BY amount;

-- 51. Aggregálás
-- Mit figyelj: Aggregate és Sort, befoglaló idők nem összeadhatók.
SELECT customer_id,sum(amount) AS total FROM spv_playground.orders GROUP BY customer_id ORDER BY total DESC;

-- 52. Materializált CTE
-- Mit figyelj: CTE Scan és külső szűrés, PostgreSQL 12+.
WITH q AS MATERIALIZED (SELECT * FROM spv_playground.orders) SELECT id FROM q WHERE customer_id=1;

-- 53. Beolvasás nagy hányadon
-- Mit figyelj: Seq Scan is lehet helyes választás; ne legyen önmagában hiba.
SELECT id FROM spv_playground.orders WHERE customer_id>10;

-- 54. Részleges index feltétele
-- Mit figyelj: A részleges index választható; használata nem garantált.
SELECT id FROM spv_playground.orders WHERE customer_id=1 AND status='paid';

-- 55. NULL különbözőség
-- Mit figyelj: A NULL városok kimaradnak.
SELECT id FROM spv_playground.customers WHERE city <> 'Budapest';

-- 56. NULL is különböző
-- Mit figyelj: A NULL városok is bekerülnek; nem automatikusan egyenértékű csere.
SELECT id FROM spv_playground.customers WHERE city IS DISTINCT FROM 'Budapest';

-- 57. COUNT oszlop és csillag
-- Mit figyelj: COUNT(city) nem számolja a NULL-t.
SELECT count(*) AS all_rows,count(city) AS named_city FROM spv_playground.customers;

-- 58. LEFT JOIN utólagos szűrése
-- Mit figyelj: A pár nélküli ügyfelek eltűnnek.
SELECT c.id,o.status FROM spv_playground.customers c LEFT JOIN spv_playground.orders o ON o.customer_id=c.id WHERE o.status='paid';

-- 59. LEFT JOIN kapcsolati szűrése
-- Mit figyelj: A pár nélküli ügyfelek megmaradnak; eltérő jelentés.
SELECT c.id,o.status FROM spv_playground.customers c LEFT JOIN spv_playground.orders o ON o.customer_id=c.id AND o.status='paid';

-- 60. Hosszabb IN-lista
-- Mit figyelj: Tervezési időt is nézd; ANY-ra cserélve nem garantált gyorsulás.
SELECT id FROM spv_playground.customers WHERE id IN (1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,32,33,34,35,36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,54,55,56,57,58,59,60,61,62,63,64,65,66,67,68,69,70,71,72,73,74,75,76,77,78,79,80,81,82,83,84,85,86,87,88,89,90,91,92,93,94,95,96,97,98,99,100,101,102,103,104,105,106,107,108,109,110,111,112,113,114,115,116,117,118,119,120,121,122,123,124,125,126,127,128,129,130,131,132,133,134,135,136,137,138,139,140,141,142,143,144,145,146,147,148,149,150,151,152,153,154,155,156,157,158,159,160,161,162,163,164,165,166,167,168,169,170,171,172,173,174,175,176,177,178,179,180,181,182,183,184,185,186,187,188,189,190,191,192,193,194,195,196,197,198,199,200,201,202,203,204,205,206,207,208,209,210,211,212,213,214,215,216,217,218,219,220,221,222,223,224,225,226,227,228,229,230,231,232,233,234,235,236,237,238,239,240,241,242,243,244,245,246,247,248,249,250,251,252,253,254,255,256,257,258,259,260,261,262,263,264,265,266,267,268,269,270,271,272,273,274,275,276,277,278,279,280,281,282,283,284,285,286,287,288,289,290,291,292,293,294,295,296,297,298,299,300);
