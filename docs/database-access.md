# Adatbázis-hozzáférés

## Kapcsolat és titkosítás

A mentett profil csak a kapcsolat beállításait tartalmazza; a jelszót újra be kell írni. Alapértelmezett mód: TLS teljes tanúsítvány-ellenőrzéssel (VerifyFull). Ehhez a kiszolgáló nevét és a tanúsítvány megbízhatóságát is helyesen kell beállítani. Tanúsítványhibát ne a TLS kikapcsolásával kerülj meg távoli szerveren.

TLS Disable módban nem loopback címnél a Kapcsolat tesztelése és a Kapcsolat használata is megerősítést kér a hálózati kérés előtt. A nemleges válasz az alapértelmezett. A program nem tiltja a védett csatornán használt kapcsolatot. A localhost / loopback kivétel nem bizonyítja önmagában az alagút vagy a mögöttes szerver biztonságát.

## Külön, szűk jogosultságú szerepkör

Ne a postgres/superuser fiók legyen az alkalmazás szokásos felhasználója. Adminisztrátorként, a tesztadatbázisban például:

```sql
CREATE ROLE sqlplan_reader LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;
GRANT CONNECT ON DATABASE szakdoga_teszt TO sqlplan_reader;
GRANT USAGE ON SCHEMA szakdoga_lab TO sqlplan_reader;
GRANT SELECT ON ALL TABLES IN SCHEMA szakdoga_lab TO sqlplan_reader;
ALTER ROLE sqlplan_reader SET default_transaction_read_only = on;
```

A jelszót biztonságosan, az adminisztrációs felületen vagy psql-ben a `\password sqlplan_reader` paranccsal állítsd be. A fenti példát a saját adatbázis- és sémanevedhez igazítsd. Új táblákra külön jogosultságkezelés szükséges; a GRANT nem terjed ki automatikusan a jövőben létrehozott táblákra.

A read-only alapbeállítás nem helyettesíti a jogosultságokat. Ellenőrizni kell a szerepkör tagságait, a PUBLIC jogosultságait, az elérhető függvényeket (különösen SECURITY DEFINER), kiterjesztéseket és külső hozzáféréseket is. Ismeretlen SQL-t elkülönített tesztadatbázison vizsgálj.

## Mit futtat az alkalmazás?

A becsült tervlekérés EXPLAIN, a mérés EXPLAIN ANALYZE: utóbbi ténylegesen végrehajtja a SELECT-et. A validátor egy SELECT-et enged, kizárja az INTO-t, a sorzárolást és az adatot módosító CTE-t. Read-only tranzakció, statement_timeout és lock_timeout korlátozza a futást, a tranzakció visszagörgetéssel zárul.

Ezek nem alkotnak teljes sandboxot. A SELECT függvényeket hívhat; külső mellékhatásokat vagy minden erőforrás-terhelést a read-only tranzakció nem akadályoz meg. A becsült terv készítésekor is történhet függvénykiértékelés a tervezés részeként. A rollback nem von vissza külső mellékhatást.

A javasolt SQL eredményazonosságát az alkalmazás nem bizonyítja. A méréseket azonos környezetben, reprezentatív adatokkal értékeld; egyetlen futási pár nem bizonyít tartós gyorsulást.

Források: [PostgreSQL EXPLAIN](https://www.postgresql.org/docs/current/sql-explain.html), [SET TRANSACTION](https://www.postgresql.org/docs/current/sql-set-transaction.html), [Function volatility](https://www.postgresql.org/docs/current/xfunc-volatility.html).
