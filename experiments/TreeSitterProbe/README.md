# Tree-sitter próba: SELECT-ek pontos helye PL/pgSQL-ben

**Döntés: a kipróbált nyelvtannal most nem érdemes lecserélni az éles megoldást.** A forráspozíciók közvetlenül elérhetők, és az ismétlődő skalár lekérdezések kezelése javul, de a lefedettség visszaesik, a teljes integráció pedig nem lett kisebb. Ez egy külön konzolos kísérlet; az alkalmazás nem hívja, a meglévő feldolgozókód változatlan.

Alap: `a94f22226d29d84fde8fd542cc3198dafb6a03f6`, `pgsqlparser` 2.1.0. Kísérleti ág: `experiment/tree-sitter-select-spans`.

## Mit vizsgáltunk?

A PL/pgSQL Tree-sitter-fája megadja az SQL-t tartalmazó `sql_expression` csomópontok bájtpozícióját. Ez kiválthatná a `PlpgsqlRoutineDocument.Locate` szöveges visszakeresésének egy részét. A csomópont azonban **nem az SQL szintaxisfája**: a belső SELECT-ekhez, az INSERT SELECT kiválasztásához és a megjegyzések leválasztásához a meglévő PostgreSQL-scannert és AST-t továbbra is használjuk.

A próba lépései:

1. A kézzel összeállított korpuszban `«q»…«/q»` jelöli a várt tartományt. A jelölések eltávolításakor C# UTF-16 pozíciók keletkeznek; ez a két megvalósítástól független elvárt eredmény.
2. A meglévő natív PostgreSQL parser ellenőrzi a teljes függvény/eljárás szintaxisát.
3. A jelenlegi `PlpgsqlRoutineDocument.Parse` és az új `SelectLocator` egymástól függetlenül keres forrástartományokat. Az összes kezdőpozíciónak és hossznak pontosan egyeznie kell, a találatok száma önmagában nem elég.
4. Minden helyesen megtalált kísérleti tartomány elé megjegyzést illesztünk, és újra parse-oljuk a teljes definíciót. Ez a visszaillesztési határ **szintaktikai próbája**, nem SQL-optimalizálás vagy adatbázisos eredményegyezés-vizsgálat.
5. Két további hibás törzsnél ellenőrizzük, hogy a hibajavító Tree-sitter-fa alapján egyetlen tartományt sem adunk ki.

A korpusz a `PlpgsqlExtractionTests` eseteit adaptálja és határesetekkel bővíti: RETURN QUERY, SELECT INTO három helyen, PERFORM, FOR, INSERT SELECT/CTE/RETURNING, skalár alkérdések, dinamikus SQL, `variable_conflict`, megjegyzések, Unicode/emoji és CRLF. Ez célzott próba, nem a PostgreSQL teljes nyelvi megfelelőségi tesztje. A biztonsági tiltásoknál a várt tartománylista üres.

## Mért eredmény

Linux x64, .NET SDK 8.0.428, Release, az alább rögzített upstream verziókkal. A [Linux/Windows CI](https://github.com/Juhi111/Szakdolgozat/actions/runs/50158971439) mindkét platformon sikeresen reprodukálta az eredményt; a [teljes alkalmazás CI-je](https://github.com/Juhi111/Szakdolgozat/actions/runs/50158971361) is sikeres:

| Mérőszám | Jelenlegi megoldás | Tree-sitter próba |
|---|---:|---:|
| Teljesen pontos eset | 31 / 32 | 28 / 32 |
| Megtalált várt tartomány | 38 / 40 | 36 / 40 |
| Tévesen kijelölt tartomány a korpuszban | 0 | 0 |
| Hiányzó tartomány | 2 | 4 |

A Tree-sitteres 36 tartomány visszaillesztési szintaxispróbája sikerült; a két hibás bemenetet elutasította. A `TreeRejectedCases = 4` külön mező három nyelvtani elutasítást és egy szándékos `variable_conflict` tiltást számol; **nem azonos** a négy lefedettségi hiánnyal.

| Eltérő eset | Jelenlegi megoldás | Tree-sitter próba |
|---|---|---|
| Két azonos skalár SELECT ugyanazon a soron | Mindkettőt kihagyja az egyértelmű helyazonosítás hiánya miatt | Mindkettő helye pontos |
| Unicode és egymásba ágyazott blokkmegjegyzés | Pontos | Nyelvtani hibát jelez |
| Idézőjeles változónév: `"érték🙂"` | Pontos | Nyelvtani hibát jelez |
| Idézőjeles blokkcímke: `<<"belső blokk">>` | Pontos | Nyelvtani hibát jelez |
| Önállóan vizsgált beágyazott blokkmegjegyzés | Pontos | Hiba nélkül parse-ol, mégis kihagyja a SELECT-et |

Az utolsó eset különösen fontos: önmagában a `has_error == false` nem garantálja a kívánt csomópontok felismerését. A mérésben nem jelentkezett téves tartomány, de ez nem általános biztonsági bizonyítás. A nyelvtani hiányok a **rögzített PL/pgSQL-nyelvtanra** vonatkoznak, nem a Tree-sitter motor általános korlátai.

## Egyszerűbb lett-e?

Fizikai sorok, üres sorokkal és megjegyzésekkel együtt:

| Rész | Sor | Szerep |
|---|---:|---|
| Jelenlegi `Locate` metódus | 77 | A kiváltás célpontja; az INTO-rész azonosítását is végzi |
| Kísérleti `SelectLocator.cs` | 88 | CST-bejárás, kontextus, belső SELECT-ek, tiltások |
| Kísérleti `NativeTree.cs` | 60 | C API, natív erőforrások, UTF-8 → UTF-16 |
| Kísérleti `build_native.py` | 51 | Rögzített források letöltése, Linux/Windows natív fordítás |

A két új C# fájl együtt 148 sor; ehhez jön a fordítás és a platformonkénti CI. A futtató és a tesztadatok külön mérési infrastruktúrát jelentenek. A sorok nem teljesen azonos felelősségűek: a próba más meglévő részfeladatokat is ismétel, ugyanakkor **nem szolgáltatja az INTO célrészét**, és nem készíti elő a változóhelyettesítést. Ezért a `148 − 77` sem tekinthető egy kész migráció nettó változásának.

A 458 soros `PlpgsqlRoutineDocument` egészét biztosan nem lehetne törölni: változókezelés, SQL-előkészítés, INTO/PERFORM visszaállítás, biztonsági ellenőrzés és a teljes definíció összeállítása továbbra is kell. A meglévő PL/pgSQL parser a változómodell miatt is maradna. Hibánál a régi megoldásra visszaeső kettős út még növelné a kódot.

**Következtetés:** jelen állapotában nincs igazolt nettó egyszerűsödés, viszont van lefedettségi visszaesés és új natív függőség. Az ismétlődő skalár kifejezések jobb helyazonosítása hasznos cél; elsőként a meglévő parser pontos forráspozícióinak upstream bővítését érdemes megvizsgálni. A Tree-sitter irány akkor mérhető újra, ha a nyelvtan hiányai javulnak, vagy a szerkesztő inkrementális szintaxiskiemelése miatt amúgy is szükség lenne rá.

## Futtatás

Előfeltétel: .NET 8 SDK, Python 3, Git, C11 fordító. Linuxon `cc`, Windowson Visual Studio 2022 C++ Build Tools, **x64 Native Tools Command Prompt**. A letöltött források és binárisok `.native/` alatt maradnak, Git figyelmen kívül hagyja őket.

A repó gyökeréből, Linuxon:

```sh
python3 experiments/TreeSitterProbe/build_native.py
dotnet build experiments/TreeSitterProbe -c Release -m:1
dotnet experiments/TreeSitterProbe/bin/Release/net8.0/TreeSitterProbe.dll experiments/TreeSitterProbe/.native/libtree_sitter_probe.so experiments/TreeSitterProbe/corpus.json experiments/TreeSitterProbe/results.local.json
```

Windowson ugyanaz, `python` paranccsal és `experiments/TreeSitterProbe/.native/tree_sitter_probe.dll` fájlnévvel a `.so` helyén. A script macOS buildágat is tartalmaz, de azt ez a próba nem ellenőrzi.

A `--sources <könyvtár>` kapcsolóval meglévő `runtime/` és `postgres/` checkout adható meg; a script ellenőrzi a commitot és a tiszta munkafát. Az upstream SQL parser Git LFS-állományát nem tölti le: a próba csak a PL/pgSQL nyelvtant használja.

A [külön CI](../../.github/workflows/tree-sitter-probe.yml) Linuxon és Windowson fordít és futtat, a teljes pozíciójelentést artifactként menti. **A zöld CI a rögzített kísérleti eredmény reprodukálását jelenti, nem 32/32 nyelvi lefedettséget.** A `corpus.json` rögzíti az ismert sikeres/hiányos eseteket mindkét implementációra. Új téves tartomány, megváltozott lefedettség, sikertelen szintaxispróba vagy buildhiba hibás futást eredményez. A teljes alkalmazás szokásos CI-je külön fut.

## Források és licencek

- [Tree-sitter C API és forráspozíciók](https://tree-sitter.github.io/tree-sitter/using-parsers/2-basic-parsing.html).
- [Tree-sitter runtime v0.25.10](https://github.com/tree-sitter/tree-sitter/tree/da6fe9beb4f7f67beb75914ca8e0d48ae48d6406), commit `da6fe9beb4f7f67beb75914ca8e0d48ae48d6406`, MIT.
- [gmr/tree-sitter-postgres PL/pgSQL nyelvtan](https://github.com/gmr/tree-sitter-postgres/tree/efc03235e040e23a9d919ebec9dc38dabe003f3f/plpgsql), commit `efc03235e040e23a9d919ebec9dc38dabe003f3f`, BSD-3-Clause.
- [A beágyazott SQL-t olvasó upstream scanner](https://github.com/gmr/tree-sitter-postgres/blob/efc03235e040e23a9d919ebec9dc38dabe003f3f/plpgsql/src/scanner.c): az SQL-kifejezések átlátszatlan szövegrészek; külön SQL-nyelvtannal dolgozhatók fel tovább.

A teljes licencszövegek a [licenses](licenses/) könyvtárban találhatók. Upstream forráskódot és binárist nem másolunk a verziókezelt alkalmazásba; a build letölti és fordítja a rögzített forrásokat. Az adapter és a mérőprogram a projekt saját kísérleti kódja.
