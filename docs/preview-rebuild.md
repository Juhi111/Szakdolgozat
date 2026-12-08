# A gyors optimalizálási felület bővítései

Ág: `feature/quick-optimization-ui-preview`.

A munkarészek külön commitokban kerülnek fel az ágra. A kipipált részek kódja és ellenőrzése elkészült; a GitHub Actions külön Linux- és Windows-ellenőrzést futtat.

- [x] Rutinok tömeges vizsgálata: SELECT-ek kigyűjtése, átírási javaslatok, külön indítható mérés.
- [x] Rövid SQL-tudástár: alapfogalmak, szabálymagyarázatok és fogalmi hivatkozások.
- [x] Kvíz beépítése a gyors optimalizálási felületbe.
- [x] Eredeti és javasolt végrehajtási tervek, diagnosztika és kapcsolódó magyarázatok.
- [x] EXPLAIN JSON betöltése adatbázis nélkül, opcionális SQL-lel és megerősített párosítással.
- [x] Előzmények: elemzések és mérések mentése, visszanyitása és PDF-exportja.
- [x] Beállítások, automatikus előzménymentés és megerősített előzménytörlés.
- [x] Összesített fordítási és regressziós ellenőrzés.

## Ellenőrzési korlátok

A WPF-felület tényleges futtatásához Windows szükséges. A Linuxon futó tesztek, a Windows-célú fordítás és a GitHub Actions Windows-tesztjei külön ellenőrzések; a fordítás önmagában nem jelent kézi felületi tesztet.

A helyi teljes Core/Infrastructure tesztfutásban 743 teszt sikeres, 20 élő adatbázisos teszt kihagyva. A hordozható ViewModel-projektben 43 teszt sikeres, köztük a főfelület integrációs esetei. A Desktop és a Windows-tesztek keresztfordítása sikeres. A CI külön PostgreSQL-integrációt és Windows WPF-teszteket futtat.

## Rövid kézi ellenőrzés Windows alatt

1. A tudástárban keress az „index” szóra, majd kövesd a B-fa hivatkozást. A kvíz feladatsora lapváltáskor maradjon meg.
2. Kérj javaslatot egy SELECT-re, majd indíts mérést. Nézd meg mindkét tervet és egy diagnosztikai találat csomópontját.
3. A rutinok vizsgálatánál ellenőrizd a kihagyott rutinok indoklását. A bejárás önmagában nem futtatja a SELECT-eket; mérést külön indíts.
4. Tölts be EXPLAIN JSON-t kapcsolat nélkül, majd opcionális SQL-t. Több utasításnál válassz párost és erősítsd meg.
5. Ments forrásokkal és források nélkül is. Nyisd vissza, exportáld PDF-be, majd ellenőrizd az automatikus mentést és a törlés megerősítését.

A rutinbejáró a statikus SQL-törzseket és az egyszerű PL/pgSQL `RETURN QUERY SELECT` törzseket támogatja. Helyi változó, vezérlési szerkezet, dinamikus SQL vagy írást tartalmazó törzs esetén indoklással kihagyja a rutint.
