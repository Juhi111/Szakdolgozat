# Gyors optimalizálás

A főnézet öt füle: **SQL és rutin**, **Eredmények**, **Tervek**, **Javasolt SQL**, **Részletek**. A fülek közötti váltás csak a már elkészült adatokat mutatja, nem indít SQL-futtatást vagy mérést. A tudástár, kvíz, diagnosztika, offline elemzés és előzmények a menüsorból érhetők el.

## Szokásos munkamenet

1. Az **Adatbázis → Kapcsolat beállítása** ablakban válassz kapcsolatot. Újranyitáskor a kijelölt kapcsolat adatai látszanak; az utolsó kapcsolatteszt külön visszajelzést kap.
2. Illessz be SQL-t, vagy használd az **SQL és rutin** nézet fájlbetöltő részét. Betöltés után a szerkesztő jelenik meg, az állapotsor mutatja a fájl nevét.
3. Az **Optimalizálás és összehasonlítás** egyetlen folyamatban készít javaslatot, ellenőrzi az eredményeket és elvégzi az ismételt méréseket. Az eredeti és a javasolt SELECT-ek lefutnak. Alapból öt, gyors mérésnél három mérési pár készül.
4. Az **Eredmények** nézet röviden mutatja az eredményellenőrzést, a két futásidőt és az eltérést. A két végrehajtási terv a **Tervek**, az átírt lekérdezés és a változások a **Javasolt SQL**, a részletes mérési adatok és körülmények a **Részletek** fülön találhatók. Ha a feldolgozás közben másik nézetre váltasz, a program nem vált vissza önkényesen.

Ha nincs alkalmazható átírás, az eredeti SELECT mért terve és diagnosztikája készül el. A **Csak SQL-javaslatok** gomb mérés nélkül elemez, majd a **Javasolt SQL** fület nyitja meg. A **Terv lekérése** a **Tervek** fülön jeleníti meg a tervet. A külön tervlekérés becsült/mért módja nem változtatja meg az egygombos optimalizálás mérési menetét.

A tervben kattints egy műveletre a részleteihez. Összehasonlításkor a **Kijelölés részletei** megmutatja a kiválasztott művelet eredeti és javasolt változatát; kijelölés nélkül rövid útmutatót kapsz.

## Rutinok és felületürítés

- **Adatbázis → Egy rutin keresése és optimalizálása:** válassz függvényt vagy eljárást, add meg a tesztértékeket, majd használd a kijelölt rutin saját optimalizálási gombját.
- **Adatbázis → Összes rutin vizsgálata és mérése:** bejárás, javítható SELECT-ek és kihagyási indokok, majd külön vagy tömeges mérés. A rutin definíciója ettől nem módosul. Az egyedi rutin adatbázisba írása továbbra is az ellenőrzött előnézet külön alkalmazási művelete.
- **Fájl → Felület ürítése:** megszakítja az elemzéseket, eltávolítja a bemeneteket és az eredményeket. A kiválasztott kapcsolat és a lemezre mentett előzmények megmaradnak.
- **Beállítások → Alkalmazás beállításai:** az automatikus előzménymentés és a forrásmegőrzés itt állítható.

Az ékezetes SQL és a natív parser közötti hívás explicit UTF-8-at használ Windows alatt is. A forráspozíciók a parser bájtpozícióiról csak a szövegkivágás és a kijelölés határán alakulnak át .NET-karakterpozícióra.
