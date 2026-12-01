# EXPLAIN Gyakorlótér

A `feature/explain-practice` ág a 40 témás tudástár (`feature/interactive-knowledge-base`, `92110d9`) folytatása.

Főablak → **Gyakorlótér**. Az ablak újranyitása a meglévő munkamenetet hozza elő.

## Feladatok és módok

16 beépített feladat, ebből 5 csomópont-kijelölés és 11 feleletválasztás. Az egyik feladat két terv összehasonlítását kéri. Témák: beolvasás, rendezés és lemezhasználat, sorbecslés, bitmap recheck, ismételt keresés, loops, befoglaló idő, költség, kis táblák, index-only scan, buffers, LIMIT, hash batch, workerek, rendezést kiváltó index és JIT.

- **Gyakorlás:** azonnali magyarázat, segítség, újrapróbálkozás, csomópontos megoldás kiemelése és tudástári link.
- **Tudáspróba:** segítség és megoldás nélkül, egyszer rögzíthető válaszok. Magyarázat és ajánlott cikkek csak lezárás után.
- Bármelyik feladatra vissza lehet lépni; a válaszok megmaradnak.
- Lezárás akkor lehetséges, ha minden feladatra érkezett érvényes válasz.
- A pontszám az **első rögzített választ** értékeli, nem javítható ismételt próbálkozással. Gyakorlásban a segítség nélkül sikerült első válaszokat külön számoljuk.
- Az összegzés témánkénti eredményt, első és helyes választ, indoklást, téves választás magyarázatát és kapcsolódó tudástári hivatkozást mutat.
- Az eredmény csak az ablak élettartamáig marad meg. Folyamatban lévő munka törlése/bezárása előtt figyelmeztetünk. Nincs még tartós haladásmentés vagy véletlen feladatsor.

## Adatok és biztonságos elkülönítés

A tervek **kézzel szerkesztett, oktatási minták**, nem valós adatbázismérések. A teljes eredeti EXPLAIN helyett a kérdéshez szükséges mezőket tartalmazzák. A hiányzó adat nem nulla. Az SQL feladatleírás, nem futtatjuk.

A gyakorlótér nem használ adatbázis-szolgáltatást és nem módosítja a főablak elemzését. A `PlanGraphView` meglévő rajzolását használja. Az `IsExercise` mód elrejti az automatikus narratívát, műveletmagyarázó tooltipet és a megoldást segítő részleteket. A kiválasztott csomópont tényszerű mezői külön olvashatók. A fa alapértelmezett gyökérkijelölése **nem számít válasznak**: külön kattintás és rögzítés kell.

A minták a `Core/Practice/Content/exercises.json` beágyazott erőforrásban vannak; új feladathoz ugyanaz a séma használható. A katalógus egyedi azonosítókat, válaszkulcsot, csomópont-útvonalat, véges számadatokat és létező tudástári cikket ellenőriz. A modellek munkamenetenként újak, a gráfhoz másolat készül.

## Ellenőrzés

Core-tesztek: SQL szintaxis, a csomópontos megoldások és tényleges mezők összhangja, első válasz pontozása, segítség, hibás válaszok, lezárás, tudáspróba információ-visszatartása, független munkamenetek.

Windows-tesztek: valódi WPF kattintás az 5 helyes csomópontra, rádiógombos válaszok, mind a 16 feladat, lezárás, visszalépés és vizsgamód. A CI `windows-test-results` csomagjában `knowledge/practice-*.png` képek készülnek a felületről.

A szakmai háttér és a verziózott PostgreSQL-dokumentáció a feladatokhoz kapcsolt tudástári cikkekből érhető el.

## Áttekinthetőbb navigáció

A felső haladássáv a rögzített válaszok arányát mutatja. A számozott gombokkal közvetlenül elérhető minden feladat; a pipa rögzített választ jelent, nem helyes választ. Tudáspróbában így nem szivárog ki az értékelés. A „Következő megválaszolatlan” gomb a sor végéről az elejére is visszalép. A kijelölt művelet fő mutatóit magyarul, egységgel mutatjuk.

## Hol vannak a válaszok?

Egyetlen, fix sorrendű, 16 kérdéses készlet van, két játékmóddal; nem két külön kérdéssor. A `SqlPlanVisualizer.Core/Practice/Content/exercises.json` fájlban az `Answer` a helyes opció azonosítója vagy a tervcsomópont útvonala. Az `Explanation` a megoldás indoklása, az `Options[].Feedback` az egyes választások magyarázata, a `Hint` a segítség. A fájl beágyazott erőforrásként a program része, nem adatbázisból vagy külső szolgáltatásból jön.

A felhasználó első és legutóbbi válaszát a `PracticeSession` memóriabeli szótárai tárolják; a még nem rögzített kijelöléseket a `PracticeWindow` tartja. Nem készül válaszfájl, adatbázisrekord vagy tartós eredménytörténet. Ez helyi tanulási eszköz, nem titkos válaszkulcsú vizsgarendszer.
