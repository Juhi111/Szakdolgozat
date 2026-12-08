# Gyors optimalizálás

A főnézet öt füle: **SQL és rutin**, **Eredmények**, **Tervek**, **Javasolt SQL**, **Részletek**. A fülek közötti váltás csak a már elkészült adatokat mutatja, nem indít SQL-futtatást vagy mérést. A tudástár, kvíz, diagnosztika, offline elemzés és előzmények a menüsorból érhetők el.

## Szokásos munkamenet

1. Az **Adatbázis → Kapcsolat beállítása** ablakban válassz kapcsolatot. Újranyitáskor a kijelölt kapcsolat adatai látszanak; az utolsó kapcsolatteszt külön visszajelzést kap.
2. Illessz be SQL-t, vagy használd az **SQL és rutin** nézet fájlbetöltő részét. Betöltés után a szerkesztő jelenik meg, az állapotsor mutatja a fájl nevét. Új SQL vagy egy fájl újbóli betöltése üríti az aktuális javaslatokat, terveket és méréseket, azonos fájltartalomnál is. A mentett előzmények megmaradnak. A gyors felület egy SELECT-et kezel egyszerre.
3. Az **Optimalizálás és összehasonlítás** egyetlen folyamatban készít javaslatot, ellenőrzi az eredményeket és elvégzi az ismételt méréseket. Az eredeti és a javasolt SELECT-ek lefutnak. Alapból öt, gyors mérésnél három mérési pár készül.
4. Az **Eredmények** nézet röviden mutatja az eredményellenőrzést, a két futásidőt és az eltérést. A két végrehajtási terv a **Tervek**, az átírt lekérdezés a **Javasolt SQL**, az átírások okai és példái a **Részletek** fülön találhatók. Ha a feldolgozás közben másik nézetre váltasz, a program nem vált vissza önkényesen.

Ha nincs alkalmazható átírás, az eredeti SELECT mért terve és diagnosztikája készül el. A **Csak SQL-javaslatok** gomb mérés nélkül elemez, majd a **Javasolt SQL** fület nyitja meg. A **Terv lekérése** a **Tervek** fülön jeleníti meg a tervet. A külön tervlekérés becsült/mért módja nem változtatja meg az egygombos optimalizálás mérési menetét.

A fejléc **Vissza** gombja (Alt+Bal) az előző felületre visz. Így a tudástári link után visszatérhetsz az SQL-hez. A tudástáron belüli cikkváltáshoz a helyi visszalépés is megmarad.

A **Javasolt SQL → Opcionális átírások** részben külön választhatsz ki olyan módosításokat, amelyek az eredményt is megváltoztathatják. A leírás elmondja, mit jelent az adott választás. A változat elkészítése nem futtat lekérdezést; a mérést külön kell indítani. A korábbi javaslatok és méréseik megmaradnak. A külső SELECT `*` és `alias.*` elemei helyére külön megadhatod a szükséges oszlopokat, például `o.id, o.ordered_at`. A külön kiírt oszlopok megmaradnak. Belső SELECT vagy UNION-ág csillagaira külön jelzés figyelmeztet. Az opcionális rész a lap tetején jelenik meg, ha van választás vagy ilyen jelzés.

A javaslatkártya **Ellenőrzés és mérés** gombja sikeres befejezés után az **Eredmények** fülre visz. Ha a mérés közben másik lapra léptél, a választott lap marad nyitva.

A **Részletek** fül minden átírásnál megmutatja, mi változott és miért segíthet. Az azonos szabályhoz tartozó magyarázat csak egyszer jelenik meg, a helyek számával. A mérési körök a lap alján külön lenyithatók.

A tervben kattints egy műveletre a részleteihez. Összehasonlításkor két fül marad: a tervek és a változások. A kijelölt műveletről rövid ismertető jelenik meg: mit csinál, mikor jó és mikor lehet lassú. A kattintás nem keres hozzá párt a másik tervben. A tényleges terv- és SQL-megállapítások is itt láthatók, ha az elemzés talált ilyet. A sorszámok lenyitható magyarázata a kijelölt művelet saját adatait használja; nem visz el a tudástárba. Az eredeti és a javasolt terv JSON-ként is menthető a már elkészült mérésből, újrafuttatás nélkül. A forrás nélküli mentett előzményből nincs JSON-export.

A további tervnézeti fejlesztések a [tervösszehasonlítás fejlesztési jegyzetében](plan-comparison-roadmap.md) szerepelnek.

## Rutinok és felületürítés

- **Adatbázis → Egy rutin keresése és optimalizálása:** válassz függvényt vagy eljárást, add meg a tesztértékeket, majd használd a kijelölt rutin saját optimalizálási gombját. Ez javaslatot készít és mér; a tárolt eljárást vagy függvényt nem írja át. A mentés külön lépés: **Javasolt SQL → Rutinmódosítás előnézete → Alkalmazás az adatbázison**.
- **Adatbázis → Összes rutin vizsgálata és mérése:** bejárás, javítható SELECT-ek és kihagyási indokok, majd külön vagy tömeges mérés. A mérés után a lista jelzi az elkészült elemeket, és az első megmért SELECT lesz kijelölve. A **Mért tervek megnyitása** vagy az adott változat saját tervgombja újrafuttatás nélkül a **Tervek** fülre visz; a fejléc Vissza gombjával visszatérhetsz a listára. A rutin definíciója ettől nem módosul. Az egyedi rutin adatbázisba írása továbbra is az ellenőrzött előnézet külön alkalmazási művelete.
- **Fájl → Felület ürítése:** megszakítja az elemzéseket, eltávolítja a bemeneteket és az eredményeket. A kiválasztott kapcsolat és a lemezre mentett előzmények megmaradnak.
- **Beállítások → Alkalmazás beállításai:** az automatikus előzménymentés és a forrásmegőrzés itt állítható.

Az ékezetes SQL és a natív parser közötti hívás explicit UTF-8-at használ Windows alatt is. A forráspozíciók a parser bájtpozícióiról csak a szövegkivágás és a kijelölés határán alakulnak át .NET-karakterpozícióra.
