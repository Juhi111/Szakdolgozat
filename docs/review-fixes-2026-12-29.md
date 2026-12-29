# A fájlonkénti review javításai – 2026. december 29.

Kiindulás: `a0346853a82efd036113067ed0531cd40404b0f4`, `feature/parser-2-migration`.
A teljes fájlolvasás 18 megállapítását az alábbi változtatások kezelik.

| Pont | Megoldás |
|---|---|
| R14 | Az indexelemzés egyszer tölti be a metaadat-pillanatképet; a második konkrét szolgáltatáság törölve. |
| R1 | Feladatváltás után a gyakorlótér a tárolt válasz csomópontját és adatait állítja vissza, pontozás nélkül. |
| R17 | A PostgreSQL 18-as integrációs teszt átadja a beállított jelszót. A CI PostgreSQL 16 és 18 mellett is fut. |
| R2 | A kijelölés/kiemelés a meglévő tervkártyákat frissíti. Elrendezés csak tényleges ágnyitásnál épül újra; az eltérő csomópontkulcsok tervváltáskor számolódnak. |
| R3 | Kikapcsolt részletpanel nem épül fel; bekapcsoláskor frissül. Az egyterves nézet csak egyterves módban kap adatot. |
| R4 | Egy közös csomópontmagyarázat-bejegyzés tartalmazza a rövid és részletes szöveget; a Parallel előtag kezelése közös. |
| R9 | A rutinkereső súgója a katalóguskeresést és a kiválasztás utáni előkészítést írja le. |
| R15 | A tudástári dátumleírás külön kezeli az egyszerű napi/éves tartományt és a date_trunc CASE-védelmét. |
| R18 | A README-ből kikerültek a hiányzó mérési dokumentumok hivatkozásai és az elavult szabályszám. |
| R5 | A nem hívott szolgáltatásszintű DeleteAllAsync és saját tesztje törölve; a jóváhagyott fájllistára korlátozott felületi törlés megmaradt. |
| R6 | A fogyasztó nélküli felületi mezők, értesítések, parancs, konverterág és IsEngineRule törölve, a hívók és tesztek átvezetve. |
| R12 | AstPathFormatter, a 22 collector útvonalépítése, az occurrence Location és az IsExtractionOnLeft tárolt mező törölve. Az alias- és forráspozíció-tesztek megmaradtak. |
| R11 | A validátor visszaadja a feldolgozott fát a négy közvetlenül továbbfeldolgozó hívónak. Nem történik két parse ugyanarra a bemenetre. |
| R13 | Közös LIKE-mintaelemzés, random-felismerés és a meglévő egészkonstans-olvasó; a NOT IN jelöltjeit egyszer ismerjük fel. |
| R7 | A gyakorló és tudástári ablak közös LearningButton sablont használ. |
| R8 | A két tudástári kereső közös ékezet-normalizálást használ. |
| R10 | A cikkvalidálás témánként elnevezett ellenőrzésekből áll; a join/index-eldobások vizsgálata egyszer választ ágat; a helyi formázási hibák javítva. |
| R16 | A tervváltozás-teszt a közös STA/layout/képmentő segédeket használja. Egy sorbaállító tesztkontextus maradt; a továbbhívó wrapper, duplikált megszakítási teszt és nem használt változó törölve. A katalógusteszt közös kétirányú EXCEPT ALL segédet használ. |

## Megtartott ellenőrzések

A módosított SQL újraparszolása, friss adatbázis-metaadat-ellenőrzés, rutinbemenetek/definíció/kapcsolat összetartozása, eredményegyezés, megszakítás és késői eredmények védelme megmaradt. Az AST numerikus pozíciói, az SQL-forrás kijelölése, a diagnosztikai helymegjelölés és a régi előzmények olvasása nem került törlésre. Új külső csomag nem szükséges.

## Ellenőrzés

A Core/Infrastructure helyi tesztköre 1408 sikeres, 87 kihagyott, 0 hibás teszttel futott le. A kihagyott adatbázisos/értékelési tesztek nem számítanak sikeres futásnak. A Desktop és Desktop.Tests Windows-célú keresztfordítása sikeres, 0 figyelmeztetéssel és 0 hibával; ez nem WPF-futtatás. A CI ténylegesen futtatja a WPF-teszteket, valamint a PostgreSQL 16/18 integrációkat.

Új regressziók: gyakorló csomópontválasz visszaállítása piszkozatként és rögzített válaszként; kártyaobjektumok megőrzése kijelölésnél; rejtett részletek késleltetett felépítése; ismételt fókusznál összecsukott ág feltárása; egyterves mód visszaállítása; BitmapAnd/BitmapOr/Parallel rövid magyarázatok.

## Lezáró takarítás

- A gyakorlótesztek közös STA-szálkezelőt és képmentőt használnak. A 90 másodperces időkeret, a feladatsor lezárása, az ablak felszabadítása és a CI képmappája megmaradt.
- A HAVING collector a meglévő oszlophivatkozás-összehasonlítót használja; a saját ciklus törölve. A regressziók eltérő aliasokat, minősítést, idézőjeles ékezetes neveket és kis-/nagybetűket fednek le.
- A tervkártyák kerete egyetlen bejárásban frissül. A kiemelés továbbra is megelőzi a kijelölést és a változásjelzést; a kiemelés törlése visszaállítja a megfelelő színt és vastagságot.
- A nem használt Input import és az üres szövegösszefűzés törölve.
