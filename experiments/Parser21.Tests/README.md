# PgSqlParser 2.1.0 – elkülönített migrációs próba

Ez a projekt nem része az alkalmazás solutionjének és nem hivatkozik az Infrastructure projektre.
A próba az alkalmazás 1.0.0-s parsere mellett készült, külön folyamatban.
A `feature/parser-2-migration` ágon az alkalmazás parser-, scanner- és AST-kezelése már a 2.1.0-s csomagot használja.

## Futtatás

.NET 8 SDK szükséges:

```sh
dotnet test experiments/Parser21.Tests/Parser21.Tests.csproj -c Release -m:1 -nr:false -p:UseSharedCompilation=false
```

A teljes próba **szándékosan láthatóvá teszi a csomag kompatibilitási hibáit**, ezért jelenleg hibakóddal zárul.
A használható API-k vizsgálata külön is indítható:

```sh
dotnet test experiments/Parser21.Tests/Parser21.Tests.csproj -c Release --filter 'Category!=UpstreamCompatibility'
```

## Mért eredmény

Linux x64, .NET SDK 8.0.428, PgSqlParser 2.1.0: **16 esetből 14 sikeres, 2 hibás**.
A két hibás eset ugyanannak a natív fejlécgenerálási problémának két változata:

- `"Wanted Id"` paraméterből `Wanted Id int` lesz, ami nem érvényes szintaxis.
- `"a""b"` paraméternél szintén elvész az idézőjelezés.

Ezek közvetlenül a csomagot tesztelik, az alkalmazásban már bevezetett javítás nélkül.
A nem ASCII neveket, több utasítás szöveghatárait és a scanner UTF-16 pozícióit vizsgáló esetek sikeresek.
Windows és élő PostgreSQL nem szerepelt ebben a próbában. A strukturális AST-egyezés nem adatbázisos eredményegyezési mérés.

## Mit próbáltunk ki?

| Terület | Eredmény | Következmény az alkalmazásban |
| --- | --- | --- |
| Egyelemű IN/NOT IN | `Rewrite` + `NodeEdit` + `Ast.Op` működik; NULL és típusos paraméter is szerepel | A saját csomópontcsere egyszerűsíthető |
| Ismétlődő IN-listaelemek | Homogén, nem NULL egész/szöveg listák működnek; eltérő kis/nagybetű megmarad | A szabály feltételei továbbra is saját feladatok |
| Dátumtartomány építése | `Ast.And`, `Ast.Op`, `Ast.Cast`, `Ast.Expression`, csomópont-deparse működik | A kis SQL-fragmentumok saját SELECT-burkolása kiváltható |
| SQL-rutin | A törzs ugyanazzal a próbával átírható, majd visszatehető a rutin AST-jébe | A közös SQL-motor megtartható |
| PL/pgSQL-rutin | `ParsePlpgsqlFunctions`, `Statements`, `ParseQueries` működik | A saját JSON-bejárás egy része kiváltható |
| PL/pgSQL-környezet | Az eredmény IF-kifejezést és EXECUTE szövegépítést is tartalmaz | A mérhetőség, helyi változók és dinamikus SQL szűrése nem hagyható el |
| Unicode/pozíció | `RawStmt.GetText` és a scanner közvetlen C#-indexei működnek | Az 1.x bájtpozíció-átalakítását nem szabad változatlanul továbbvinni |
| Rutinfejléc | Két idézőjelezési eset hibás | A saját javítást továbbra is meg kell tartani |

A `RewriteProbe` két szabály **szűkített API-próbája**, nem a teljes motor új megvalósítása.
Csak egyszerű SELECT WHERE feltételt vizsgál; az allekérdezéses, zároló és SELECT INTO bemenetet kihagyja.
Nem portolja a teljes szabálykatalógust, a scope-feloldást, a metaadat-ellenőrzést vagy a mérési folyamatot.
Egy bejárást végez; az ismétlődő lista egyeleművé válása után új bejárás kell a további egyszerűsítéshez.
A `Rewrite` a megadott gyökér alatti csomópontokat járja: a WHERE kifejezés cseréjéhez külön SelectStmt tartót használunk.
A csomópontépítők kimenetét deparse/parse után hasonlítjuk össze, hogy a protobuf-burkolók különbségét ne tekintsük SQL-eltérésnek.

## Javasolt döntés

**Érdemes fokozatos migrációval továbbmenni, de egyszerű csomagverzió-csere még nem indokolt.**

1. Külön migrációs ágon a parser és scanner adaptereit átvezetni; a pozíciók Unicode-tesztjeit Linuxon és Windowson lefuttatni.
2. A saját általános AST-bejárót és fragmentumgenerálást a csomag API-jára cserélni; a meglévő szabályfeltételeket megtartani.
3. Csak ezután a PL/pgSQL JSON-olvasást kiváltani. A forrásszakasz-azonosítást, visszaillesztést és mérhetőségi ellenőrzéseket külön megtartani és tesztelni.

Ez a próba nem bizonyít teljesítménygyorsulást, teljes parser-kompatibilitást vagy a rutin-visszaillesztés kiválthatóságát.

## Források és licenc

A próba saját kód; a csomag dokumentált API-ját használja. Függőség: `pgsqlparser` 2.1.0, MIT licenc.
A NuGet-csomag forráscommitja: `3a12a99401471f1b7feb6ac6c2007a9e8e065110`.

- [Parse trees: Walk, Rewrite, NodeEdit, Ast](https://mysticmind.github.io/pgsqlparser-dotnet/guide/parse-tree)
- [PL/pgSQL API](https://mysticmind.github.io/pgsqlparser-dotnet/guide/plpgsql)
- [2.0/2.1 változások és 1.x migráció](https://mysticmind.github.io/pgsqlparser-dotnet/guide/whats-new)
- [Forráskód és MIT licenc](https://github.com/mysticmind/pgsqlparser-dotnet/tree/3a12a99401471f1b7feb6ac6c2007a9e8e065110)

## Adaptermigráció állapota

A külön migrációs ágon kikerült a saját P/Invoke és a `Utf8PostgreSqlParser`.
A scanner UTF-16 pozícióit közvetlenül használjuk, az AST UTF-8 bájtpozícióinak átalakítása megmarad.
Megmarad a hibás Unicode/NUL bemenet elutasítása és az alkalmazás FormatException hibaszerződése.
A PostgreSQL 18 `ReturningClause` mezőjére átvezetett kizárás továbbra sem engedi az INSERT RETURNING forrását önálló SELECT-ként kiemelni.
Az idézőjelezési javítás továbbra is szükséges, és az alkalmazás használja.

Linuxos alkalmazástesztek: 1111 sikeres, 0 hibás, 84 adatbázisos teszt környezethiány miatt kihagyva.
A friss Unicode/scanner és PL/pgSQL regresszióteszteket a meglévő Windows CI szűrője is tartalmazza.

A Desktop és Desktop.Tests Windows-célú keresztfordítása Linuxon sikeres (0 figyelmeztetés, 0 hiba). Ez nem Windows alatti tesztfuttatás; a tényleges Windows CI és az élő adatbázisos ellenőrzés még hátravan.

## AST-migráció az alkalmazásban

Az összes collector és az átíró szabályok közös motorja a csomag `Walk`/`NodeVisit` API-jára állt át.
A feltételcserék és rutinparaméterek kötése/visszaállítása `Rewrite`/`NodeEdit` műveletekkel történik.
Kikerült a `PostgreSqlAstWalker`, `AstVisitContext`, `AstVisitEntry`, a cserélő closure-öket tároló slotlista és a saját azonosítóidéző segéd.
A fragmentumok SELECT-be csomagolása helyett `Ast`, `ParseExpression`, `ParseTypeName`, csomópont-`Deparse` és `EqualsIgnoringLocations` dolgozik.

A csomag a bejárás gyökerét és a protobuf `Node` burkolókat nem adja vissza. A collectorok ezért RawStmt gyökérről indulnak;
az önálló feltételek tartócsomópontot kapnak. A saját kód továbbra is meghatározza a WHERE/HAVING/ON határokat, a megengedett
logikai ágakat, a típus- és metaadat-feltételeket, valamint a rutin mérhetőségét. Ezek alkalmazási szabályok, nem parserpótlások.
A technikai helymegjelölés a csomag mezőneveit használja; a listaindexek és a külön lekérdezési ágak megkülönböztetése megmarad.

A törölt bejáró önálló tesztje is kikerült. A valódi elemző-, átíró- és rutinteszteket megtartottuk;
a típus- és értékfeldolgozás tesztjei további SQL-befecskendezési és érvénytelen Unicode-esetekkel bővültek.
A Windows CI immár a teljes Core/Infrastructure tesztprojektet futtatja, így az összes szabályt is ellenőrzi.
A külön PL/pgSQL JSON-feldolgozás és a forráspozíciós visszaillesztés nem része ennek az AST-migrációnak.

Ellenőrzés az AST-migráció után: **1123 sikeres, 0 hibás, 84 kihagyott teszt** (élő PostgreSQL hiányában).
A Desktop és Desktop.Tests Windows-célú keresztfordítása is sikeres: 0 figyelmeztetés, 0 hiba.
A Windows alatti futtatás eredménye csak az ág feltöltése után, a CI-ből állapítható meg.

## SQL-formázás migrációja

A megjelenítési SQL-formázás a parser `Deparse` műveletét használja `PrettyPrint = true` beállítással.
Kikerült a saját reguláris kifejezéses tokenizáló és a SELECT-ek kézi sortördelése.
A formázott SQL-t újraparszoljuk és `EqualsIgnoringLocations` segítségével ellenőrizzük.
A megjegyzések szövegét megőrizzük; a 2.1-es `Format` ismételt hívásakor növekvő záró megjegyzéstávolságot
rögzített megjegyzéstérközzel kerüljük el. A csak megjegyzést tartalmazó bemenet változatlan marad.

A rutinfejléc idézőjelezési javítása és a PL/pgSQL-fragmentumok tokenőrző megjelenítése megmarad:
a csomag nem ad teljes PL/pgSQL-formázót. A végrehajtott SQL-t a megjelenítési formázó nem módosítja.

Forrás: [Deparse és formázás](https://mysticmind.github.io/pgsqlparser-dotnet/guide/deparse-format).

## PL/pgSQL-feldolgozás migrációja

A rutin feldolgozása immár a `Parser.ParsePlpgsqlFunctions()` modelljére épül.
A dokumentum és a mérhetőségi ellenőrzés ugyanazt a `PlpgsqlFunction` objektumot használja;
a kifejezések SQL-fáját a csomag `ParseQueries()` művelete állítja elő a megfelelő parsermódban.

| Kiváltott saját kód | Helyette |
| --- | --- |
| Két általános `JsonElement`-bejáró | `PlpgsqlNode.Children`, `Descendants()`, `PlpgsqlFunction.Statements()` |
| `NativeTreeJson` tárolás és újabb `JsonDocument.Parse` | Közös `PlpgsqlFunction` objektum |
| Saját `PlpgsqlExpression` és utasításnév-lista | `PlpgsqlQuery` és `Statements()` |
| Datumok JSON-burkolóinak kézi bontása | `Datums`, `GetString`, a típuscsomópont gyermekei |
| `:=` / `=` szöveges keresése és az értékadás két felének SELECT-be csomagolása | A parser `PLAssignStmt` csomópontja és annak SQL-fája |
| SQL-rutin környezetvizsgálatának deparse/parse köre | A már meglévő `ParseResult` közvetlen vizsgálata |

A csomag nem ad minden PL/pgSQL-mezőhöz típusos tulajdonságot. Az `into`, `parseMode`, `varno`,
a diagnosztikai cél és a sorváltozók célmezői ezért továbbra is közvetlen, mezőspecifikus olvasást igényelnek.
Nincs saját általános JSON-rekurzió. Egy rövid, csomópontokra épülő bejárás örökíti a forrássort
azokra a kifejezésekre, amelyekhez a natív fa nem ad külön sorpozíciót.

A nulla sorszámú `FOREACH`-cél azonosítóját a natív szerializáló elhagyja; ezt is módosított változóként kezeljük.
Ha a csomag ismeretlen datumot kihagy, az eltolódó indexeket nem használjuk paraméterazonosításra,
hanem kihagyjuk az önálló mérést. A dinamikus SQL, a helyi változók, a táblamódosítások és az ismeretlen
mellékhatású függvények ellenőrzése megmarad. A forrásszakasz-azonosítás és visszaillesztés továbbra is saját feladat.

A regressziótesztek kiterjednek a minősített és Unicode-nevű értékadásokra, a `SELECT INTO`, `FOR`, `FOREACH`
és `GET DIAGNOSTICS` céljaira, a tömbindexben csak olvasott paraméterre, valamint a deklarációkban és
értékadásokban rejlő függvényhívásokra. A meglévő rutin- és visszaillesztési tesztek megmaradtak.

Forrás: [PL/pgSQL API](https://mysticmind.github.io/pgsqlparser-dotnet/guide/plpgsql),
[PlpgsqlTree.cs – a használt csomag forrása](https://github.com/mysticmind/pgsqlparser-dotnet/blob/3a12a99401471f1b7feb6ac6c2007a9e8e065110/src/PgSqlParser/PlpgsqlTree.cs).
A csomag API-ját használjuk; saját másolat nem került a projektbe.

Ellenőrzés: **1148 sikeres, 0 hibás, 84 kihagyott teszt**; az adatbázisos esetekhez nincs helyi PostgreSQL.
A PL/pgSQL-migráció az éles kódból nettó 50 sort töröl; a regressziótesztek és ez a leírás ezen felül szerepelnek.
A Desktop és Desktop.Tests Windows-célú keresztfordítása sikeres, 0 figyelmeztetéssel és 0 hibával.
Ez Linuxon végzett fordítás; tényleges Windows-futtatás és Windows CI ezen a változaton még nem történt.

## Forráspozíciók migrációja

A saját `PostgreSqlSourceOffsets` osztály és a `SetStatementTextRange` segédmetódus megszűnt.
Az SQL-elemzés, a SQL-nyelvű rutinok kiemelése és a módosított SELECT-ek megjelenítése a csomag
`Utf8OffsetMapper` és `RawStmt.GetText` API-ját használja. A PL/pgSQL-forrásszakaszok azonosításakor
is a mapper végzi a bájtpozíció és a C#-karakterpozíció közötti átváltást.

A bemeneti NUL- és Unicode-ellenőrzés továbbra is a parseradapterben marad: a mapper önmagában
nem helyettesíti a hibás UTF-16 bemenet elutasítását. A pontos PL/pgSQL-forrásszakasz keresése,
a `SELECT INTO` kezelése és a visszaillesztés változatlan feladat. A nulla hosszúsággal jelölt utolsó
SQL-utasítást a csomag `GetText` művelete kezeli, saját végpozíció-számítás nélkül.
A regressziók ékezetes és emoji karaktereket, több utasítást, záró pontosvesszős és anélküli SQL-t,
valamint az érvénytelen karakterhatárok elutasítását ellenőrzik.

Forrás: [Utf8OffsetMapper.cs](https://github.com/mysticmind/pgsqlparser-dotnet/blob/3a12a99401471f1b7feb6ac6c2007a9e8e065110/src/PgSqlParser/Utils/Utf8OffsetMapper.cs),
[ParseTreeExtensions.cs](https://github.com/mysticmind/pgsqlparser-dotnet/blob/3a12a99401471f1b7feb6ac6c2007a9e8e065110/src/PgSqlParser/ParseTreeExtensions.cs).

## Kimeneti oszlopnevek migrációja

A `RoutineSelectPreparation` és a `DistinctRowNumberRewriteRule` két saját `OutputName` algoritmusa
megszűnt. A neveket a parser `SelectStmt.GetOutputColumns()` művelete határozza meg, beleértve a cast,
CASE, skalár alkérdezés, VALUES és halmazművelet kimenetét. Így ezeket a PostgreSQL-elnevezési szabályokat
nem tartjuk fenn még egyszer az alkalmazásban.

A közös `SqlOutputColumns` adapter csak az alkalmazás szerververzió-védelmét tartalmazza: az alias nélküli
EXTRACT örökölt kimeneti neve régebbi szerveren eltérhet a helyi parserétől, ezért ilyen névre nem építünk
átírást vagy paraméterkötést. Explicit alias és egy ténylegesen `extract` nevű oszlop használható.
A feloldatlan csillagkimenet a rutin paraméterkötésében továbbra sem tekinthető ismert oszloplistának;
az átíró szabály saját metaadat-alapú csillagkibontása megmarad.

A tesztek a kimeneti neveket és a paraméter/oszlop ütközéseket ellenőrzik. Az adatbázisos DISTINCT-teszt
casttal, CASE-szel és skalár alkérdezéssel is összeveti a sorokat, oszlopneveket és típusokat.
A teljes helyi tesztkör: **1174 sikeres, 0 hibás, 84 kihagyott teszt**; utóbbiak élő PostgreSQL-t igényelnek.
A Windows-célú Desktop és Desktop.Tests fordítása sikeres; ez önmagában nem Windowsos tesztfuttatás.

Forrás: [QueryShape.cs](https://github.com/mysticmind/pgsqlparser-dotnet/blob/3a12a99401471f1b7feb6ac6c2007a9e8e065110/src/PgSqlParser/QueryShape.cs).
A PgSqlParser 2.1 MIT-licencű csomag API-ját hívjuk, a forrását nem másoljuk át.
A `GetReferences()` táblahivatkozásainak következő migrációs lépését az alábbi fejezet írja le.


## Táblahivatkozások és CTE-láthatóság

A metaadat-lekérés és a relációs átírások sémafeloldása a `GetReferences().Tables` eredményét használja.
Kikerült a kézi `RangeVar`-gyűjtő ciklus és a teljes dokumentum neveit egyetlen halmazba összemosó
`RewriteAst.CteNames()` segéd. Az eredeti AST-csomópontok, aliasok, utasításindexek és olvasási/írási
szerepek a parserből érkeznek; a katalógussal minősített hivatkozások korábbi kizárása megmarad.
A `FOR UPDATE OF alias` zárolási hivatkozás nem kerül tévesen új adatbázistáblaként a metaadat-kérésbe.

A PgSqlParser 2.1 `IsCte` jelzése önmagában nem követi a nem rekurzív WITH-elemek láthatósági sorrendjét.
Ezért a közös `SqlTableReferences` adapter pontosítja ezt az egy tulajdonságot:

- A nem rekurzív CTE törzse csak a korábban felsorolt testvér-CTE-ket és a látható külső CTE-ket látja.
- `WITH RECURSIVE` esetén az adott WITH-lista nevei előre is láthatók; a rekurzió megengedettségét
  továbbra is a PostgreSQL ellenőrzi, ez az adapter nem teljes szemantikai validátor.
- A CTE-nevek nem szivárognak át szomszédos lekérdezési ágakba vagy másik SQL-utasításba.
- A sémával minősített táblahivatkozás nem CTE. A nevek összevetése kis-/nagybetűhelyes.

Az adapter eredményét a tesztérték-források keresése, a típusellenőrzés és a DISTINCT csillagkibontása
is használja, AST-csomópont-azonosság alapján. A közös bemeneti fát nem módosítjuk: a csillagkibontás
előtt a dokumentumot klónozzuk, így a CTE-azonosítás és az átírás ugyanahhoz a fához tartozik.

A parser `Columns[].Table` hozzárendelésére nem tértünk át. A teljes oszlopminősítés, a helyi
lekérdezési szint ellenőrzése, a paraméterkötés, valamint a JOIN-, kulcs-, típus- és NULL-feltételek
alkalmazásspecifikus ellenőrzése megmarad. A változtatás nem próbál CTE-kimenetet fizikai oszlopig visszafejteni.

A regressziók önmagával azonos nevű, előre/hátra hivatkozó, rekurzív, beágyazott és árnyékoló CTE-ket,
Unicode-azonosítókat, több utasítást, író CTE-t és zárolási aliast fednek le. Az adatbázisos tesztek a
CTE-törzs valódi táblájának átírását, eredményegyezését, search_path-újraellenőrzését és a rutinból
vett tesztérték-mintát is vizsgálják, a rutin meghívása nélkül.

Forrás: [QueryReferences.cs – PgSqlParser 2.1](https://github.com/mysticmind/pgsqlparser-dotnet/blob/3a12a99401471f1b7feb6ac6c2007a9e8e065110/src/PgSqlParser/QueryReferences.cs),
[PostgreSQL 16 – WITH](https://www.postgresql.org/docs/16/queries-with.html).
A csomag API-ját hívjuk; a láthatósági korrekció saját alkalmazási kód, nem a csomag forrásának másolata.

Helyi ellenőrzés: **1200 sikeres, 0 hibás, 85 kihagyott teszt**; az élő adatbázisos eseteket a CI futtatja.
