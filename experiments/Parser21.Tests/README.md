# PgSqlParser 2.1.0 – elkülönített migrációs próba

Ez a projekt nem része az alkalmazás solutionjének és nem hivatkozik az Infrastructure projektre.
Az alkalmazás továbbra is az 1.0.0 csomagot használja. A két natív parserverziót külön folyamatban vizsgáljuk.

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
