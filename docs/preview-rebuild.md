# A gyors optimalizálási felület bővítései

Ág: `feature/quick-optimization-ui-preview`.

A munkarészek külön commitokban kerülnek fel az ágra. A kipipált részek kódja és ellenőrzése elkészült; a GitHub Actions külön Linux- és Windows-ellenőrzést futtat.

- [ ] Rutinok tömeges vizsgálata: SELECT-ek kigyűjtése, átírási javaslatok, külön indítható mérés.
- [ ] Rövid SQL-tudástár: alapfogalmak, szabálymagyarázatok és fogalmi hivatkozások.
- [ ] Kvíz beépítése a gyors optimalizálási felületbe.
- [ ] Eredeti és javasolt végrehajtási tervek, diagnosztika és kapcsolódó magyarázatok.
- [ ] EXPLAIN JSON betöltése adatbázis nélkül, opcionális SQL-lel és megerősített párosítással.
- [ ] Előzmények: elemzések és mérések mentése, visszanyitása és PDF-exportja.
- [ ] Beállítások, automatikus előzménymentés és megerősített előzménytörlés.
- [ ] Összesített fordítási és regressziós ellenőrzés.

## Ellenőrzési korlátok

A WPF-felület tényleges futtatásához Windows szükséges. A Linuxon futó tesztek, a Windows-célú fordítás és a GitHub Actions Windows-tesztjei külön ellenőrzések; a fordítás önmagában nem jelent kézi felületi tesztet.
