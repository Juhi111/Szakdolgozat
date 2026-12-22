# Egyszerűsítési review és megvalósítás

A 2026. december 18-i felülvizsgálat kiindulópontja az `a94f222` commit volt a
`feature/parser-2-migration` ágon. Az alábbi lista az ezen a napon végrehajtott
változtatásokat és a szándékosan megtartott határokat írja le.

| Megállapítás | Megoldás |
|---|---|
| Költséges felületi getterek | A menthetőség bemeneti egyezése a riport átvételekor számolódik. Az eredménykártyák riportváltáskor, a változásösszefoglaló tervenként egyszer készül. A bemenetváltozás továbbra is törli a riportot. |
| Többször feldolgozott rutinelőnézet | A formázás a szöveggel együtt előállítja a SELECT-tartományokat. A kiemelés nem parszolja újra a formázott PL/pgSQL-t. A vezérlő kész adatot jelenít meg; az előnézet háttérben, kérésre, rutinonként egyszer készül. |
| Ismételt SQL-tartománykeresés | A formázó és a rutintervező közös `SqlStatementRanges` segédet használ, a parser UTF-8 pozícióival. |
| Saját MVVM-infrastruktúra | CommunityToolkit.Mvvm váltotta ki a saját `AsyncRelayCommand`, `ScreenBackCommand` és `ViewModelBase` kódot. A szinkron parancsok `RelayCommand`-ot, az egyszerű setterek `SetProperty`-t használnak. A paraméter-ViewModel tulajdonságát a generátor állítja elő. |
| Eltérő kapcsolatnyitás | Minden PostgreSQL-szolgáltatás közös nyitást használ, sikertelen nyitás esetén is garantált felszabadítással. A műveletenkénti `NpgsqlDataSource`-példányok megszűntek. |
| Elérhetetlen sémaátvizsgálás | A `PostgreSqlDatabaseReviewService`, a kizárólag általa hívott `ForeignKeyIndexAnalysis` és a funkció saját tesztjei törölve. A közös metaadat-modellek, az oktatási tartalom és a korábbi szabályazonosító értelmezése megmaradtak. |
| Összefonódó felületi állapot | Az aktuális eredeti/javasolt elemzés, SQL, összehasonlítás, eredet és előzménykészítés az `AnalysisWorkspace` felelőssége. Egyetlen közzététel vagy törlés frissíti az együtt érvényes adatokat. A rutinlista és a rutinonkénti kártya külön fájlba került. |
| Túl sok tesztérték-kombináció | A keresés lustán járja be az alternatívákat az első használható teljes jelöltig, korlátozott keresési kerettel. Ha minden leképezett paraméterhez van minta és teljes jelölt, a további forrásokat kihagyja. A soron belüli kapcsolatok és az átfedések egyeztetése megmaradt. |
| JSON-alapú mélymásolás | Az előzménybe kerülő módosítható találatok és bizonyítékok eleve önálló másolatot kapnak. A teljes JSON oda-vissza alakítás megszűnt. A számított javaslatfeliratokat nem mentjük redundánsan JSON-ba. |
| Ismételt tervvalidálás | A rutintervező gyenge referenciájú cache-ben újrahasználja az azonos, változatlan forrás szerkezeti feldolgozását. A cache nem tartalmaz adatbázis-metaadatot vagy mentési engedélyt. A kiadott paraméterlisták és kötések nem módosíthatják a tárolt szerkezeti eredményt. |
| Stringalapú belső állapotok | A rutin SELECT-környezete és az elemzés eredete enum. A külső, mentett szabályazonosítók változatlanok. A már meglévő közös szabálykatalógust és gyárat megtartottuk. |
| Elavult dokumentáció | A régi és aktuális teendőket keverő review helyett ez az állapotlista a mérvadó. A nem létező dokumentumhivatkozások kikerültek. |

## Pontosítás a kapcsolatpoolról

A felülvizsgálat a rövid életű adatforrások miatt elvesző pool-újrafelhasználást
említette. A megvalósítás során a központi connection stringben kiderült, hogy
`Pooling = false`: a programban eleve nem volt bekapcsolva pooling. Ezért nem
vezetünk be új pool- vagy hitelesítőadat-cache-t. Az egységes, rövid életű
kapcsolatok megőrzik a meglévő viselkedést, és kevesebb köztes objektumot igényelnek.
Ha később méréssel indokolható a pooling, azt külön életciklus- és
hitelesítőadat-kezelési változtatásként kell megvalósítani.

## Megtartott ellenőrzések

- A módosított SQL és a teljes visszaillesztett rutin szintaktikai ellenőrzése.
- Friss metaadat-ellenőrzés és a mérési tranzakció read-only/biztonsági szabályai.
- Az aktuális definíció, a tesztértékek, a kapcsolat és a jelentés összetartozása.
- A mentés saját validálása, tranzakciója és a bizonytalan COMMIT külön kezelése.
- Megszakítás, késői eredmény és kapcsolatváltás elleni felületi védelem.
- Az egyedi és tömeges javaslás/mérés/mentés már közös útvonala.

A friss metaadat-ellenőrzéseket nem vontuk össze korlátlan cache-be. A mérési
esetek között is változhat az adatbázis. A közös parancscsomag a műveletek közötti
kizárást vagy a mentési szabályokat sem helyettesíti.

## Külső függőség és források

Új függőség: **CommunityToolkit.Mvvm 8.4.0**, MIT licenc.
A NuGet-csomagot használjuk; saját másolat vagy párhuzamos parancs-implementáció
nem maradt a projektben.

- [Projekt és licenc](https://github.com/CommunityToolkit/dotnet)
- [ObservableProperty](https://learn.microsoft.com/en-us/dotnet/communitytoolkit/mvvm/generators/observableproperty)
- [RelayCommand és AsyncRelayCommand](https://learn.microsoft.com/en-us/dotnet/communitytoolkit/mvvm/generators/relaycommand)
- [Npgsql: adatforrások és közvetlen kapcsolatok](https://www.npgsql.org/doc/basic-usage.html)

AvalonEdit, új parser, ORM, mapper, gráfelrendező vagy általános workflow engine
nem került be: a jelenlegi feladatokra nem mutattak igazolt egyszerűsítési előnyt.
A külön Tree-sitter-kísérlet nem része ennek a migrációnak.

## Ellenőrzés

A változásokhoz célzott regressziók tartoznak a stabil eredménykártyákra,
a bemenetváltozás érvénytelenítő hatására, az előnézet újrafelhasználására,
a strukturális cache forráshoz kötésére és a mélyen leválasztott előzményadatokra.
A meglévő SQL-, PL/pgSQL-, formázási és visszaillesztési tesztek megmaradtak.

A helyi környezet a Core/Infrastructure teszteket és a Windows-célú fordítást
ellenőrzi. Az adatbázisos tesztekhez a Linux CI PostgreSQL 16 szolgáltatása,
a tényleges WPF-tesztekhez a Windows CI szükséges. A végleges commit CI-jének
kimenetele az irányadó; a sorcsökkenés önmagában nem bizonyít teljesítményjavulást.

## Második egyszerűsítési kör (2026. december 22.)

- A `RoutineTestReport.Outcome` különbözteti meg a sikertelen ellenőrzést, a befejezetlen
  mérést, a hiányzó találatot és a menthető eredményt. A menthetőség és a felületi
  magyarázat ezt használja; a hiányzó vagy eltérő eredmény továbbra is blokkolja a mentést.
- A kapcsolati, tudástári, rutinkeresési és teszteset-ViewModel egyszerű tulajdonságait
  a meglévő MVVM Toolkit generálja. A privát/internal setterek és az érvénytelenítési
  szabályok hozzáférése nem bővült.
- A tudástári cikkek, táblázatok, források és a gyakorlótéri válaszok/értékelések
  XAML-adatsablonokból jelennek meg. A gyakorló állapotát `PracticeViewModel` kezeli,
  a pontozás továbbra is a `PracticeSession` feladata. A korábbi panelépítő és
  kézi állapotkirajzoló metódusok törölve; a szemléltető ábrák rajzolása megmaradt.
- A relációs előellenőrzés a meglévő gyárból csak az ismert, érintett szabályt
  hozza létre. A friss metaadat-lekérés és a javasolt SQL pontos egyezése kötelező.
  Ismeretlen vagy a javaslathoz nem illő szabály nem engedélyezi a futtatást.
- Az optimalizálási szolgáltatásokat az `OptimizationServiceFactory` állítja össze;
  az ablak konstruktora az így kapott ViewModelt köti a felülethez.

Új csomag nem szükséges. A megjelenítéshez használt WPF-megoldás forrása:
[Microsoft: Data Templating Overview](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/data/data-templating-overview).
A regressziós tesztek a hiányzó SELECT-lefedettséget, a félbeszakadt mérést,
a módosított szabályazonosítót, a gyakorlási piszkozatok megőrzését és a rögzített
válaszok zárolását is ellenőrzik. A teljes WPF-futtatás a Windows CI-ben történik.
