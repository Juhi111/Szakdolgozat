# A gyors optimalizálási felület bővítései

Ág: `feature/quick-optimization-ui-preview`.

A munkarészek külön commitokban kerülnek fel az ágra. A kipipált részek kódja és ellenőrzése elkészült; a GitHub Actions külön Linux- és Windows-ellenőrzést futtat.

- [x] Rutinok egyedi és tömeges vizsgálata közös folyamattal: SELECT-ek kiemelése, visszaillesztése, teljes rutin tesztelése, külön mentés.
- [x] Rövid SQL-tudástár: alapfogalmak, szabálymagyarázatok és fogalmi hivatkozások.
- [x] Kvíz beépítése a gyors optimalizálási felületbe.
- [x] Eredeti és javasolt végrehajtási tervek, diagnosztika és kapcsolódó magyarázatok.
- [x] EXPLAIN JSON betöltése adatbázis nélkül, opcionális SQL-lel és megerősített párosítással.
- [x] Előzmények: elemzések és mérések mentése, visszanyitása és PDF-exportja.
- [x] Beállítások, automatikus előzménymentés és megerősített előzménytörlés.
- [x] Összesített fordítási és regressziós ellenőrzés.

## Ellenőrzési korlátok

A WPF-felület tényleges futtatásához Windows szükséges. A Linuxon futó tesztek, a Windows-célú fordítás és a GitHub Actions Windows-tesztjei külön ellenőrzések; a fordítás önmagában nem jelent kézi felületi tesztet.

Az aktuális fordítási és teszteredményeket az ág [GitHub Actions futásai](https://github.com/Juhi111/Szakdolgozat/actions/workflows/build-and-test.yml) tartalmazzák. A CI külön PostgreSQL-integrációt és Windows WPF-teszteket futtat.

## Rövid kézi ellenőrzés Windows alatt

1. A tudástárban keress az „index” szóra, majd kövesd a B-fa hivatkozást. A kvíz feladatsora lapváltáskor maradjon meg.
2. Kérj javaslatot egy SELECT-re, majd indíts mérést. Nézd meg mindkét tervet és egy diagnosztikai találat csomópontját.
3. A rutinok vizsgálatánál ellenőrizd a kihagyási indokokat. Egyedi és tömeges belépéssel is ugyanazt a rutint teszteld, külön tesztadatbázist használva. A gyűjtés önmagában nem futtatja a rutinokat.
4. Tölts be EXPLAIN JSON-t kapcsolat nélkül, majd opcionális SQL-t. Több utasításnál válassz párost és erősítsd meg.
5. Ments forrásokkal és források nélkül is. Nyisd vissza, exportáld PDF-be, majd ellenőrizd az automatikus mentést és a törlés megerősítését.

A támogatott PL/pgSQL-formák, a tesztadatbázis előkészítése és a fennmaradó korlátok a [rutinok optimalizálása](routine-updates.md) leírásban szerepelnek.
