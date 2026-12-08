# Gyors optimalizálás

A főnézetben három fül maradt: **SQL és rutin**, **Eredmények**, **Tervek**. A tudástár, kvíz, diagnosztika, offline elemzés és előzmények a menüsorból érhetők el.

## Szokásos munkamenet

1. Az **Adatbázis → Kapcsolat beállítása** ablakban válassz kapcsolatot. Újranyitáskor a kijelölt kapcsolat adatai látszanak; az utolsó kapcsolatteszt külön visszajelzést kap.
2. Illessz be SQL-t, vagy válaszd a **Fájl → SQL megnyitása** műveletet. Betöltés után a szerkesztő jelenik meg, az állapotsor mutatja a fájl nevét.
3. Az **Optimalizálás és összehasonlítás** egyetlen folyamatban készít javaslatot, ellenőrzi az eredményeket és elvégzi az ismételt méréseket. Az eredeti és a javasolt SELECT-ek lefutnak. Alapból öt, gyors mérésnél három mérési pár készül.
4. Az **Eredmények** nézetben együtt látható a két futásidő mediánja, az eltérés és a két terv. A részletes magyarázatok lenyithatók. Ha a mérés közben másik nézetre váltasz, a program nem vált vissza önkényesen.

Ha nincs alkalmazható átírás, az eredeti SELECT mért terve és diagnosztikája készül el. A **Csak SQL-javaslatok** gomb mérés nélkül elemez; a külön tervlekérés becsült/mért módja nem változtatja meg az egygombos optimalizálás mérési menetét.

## Rutinok és felületürítés

- **Adatbázis → Egy rutin keresése és optimalizálása:** válassz függvényt vagy eljárást, add meg a tesztértékeket, majd használd a kijelölt rutin saját optimalizálási gombját.
- **Adatbázis → Összes rutin vizsgálata és mérése:** bejárás, javítható SELECT-ek és kihagyási indokok, majd külön vagy tömeges mérés. A rutin definíciója ettől nem módosul. Az egyedi rutin adatbázisba írása továbbra is az ellenőrzött előnézet külön alkalmazási művelete.
- **Fájl → Felület ürítése:** megszakítja az elemzéseket, eltávolítja a bemeneteket és az eredményeket. A kiválasztott kapcsolat és a lemezre mentett előzmények megmaradnak.
- **Beállítások → Alkalmazás beállításai:** az automatikus előzménymentés és a forrásmegőrzés itt állítható.

Az ékezetes SQL és a natív parser közötti hívás explicit UTF-8-at használ Windows alatt is. A forráspozíciók a parser bájtpozícióiról csak a szövegkivágás és a kijelölés határán alakulnak át .NET-karakterpozícióra.
