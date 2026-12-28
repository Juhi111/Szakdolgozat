# A 2026. december 28-i review javításai

Ág: `feature/parser-2-migration`. Kiinduló commit: `64998c4`.

| Pont | Javítás |
|---|---|
| R01 | A `SqlRewriteComparison` külön, kötelező javasolt SQL-összefoglalót kap. A normál mérés, rutinmérés, megjelenítés és előzmény-visszaállítás ezt adja tovább. |
| R02 | A SQL-folyamat és a rutinmunkafelület kölcsönösen tiltja az új műveleteket. Mindkét irány külön bekötési tesztet kapott. |
| R03 | A rutinbiztonsági ellenőrzés a meglévő, hatókört kezelő CTE-hivatkozásgyűjtőt használja. Az azonos nevű, de nem hivatkozott nézet nem akadályozza a CTE vizsgálatát. |
| R04 | A hiányok automatikus pótlása rögzíti a kézzel megadott értékeket. Ütköző javaslatból nem keletkezik új, a hiányos esetet elfedő teszteset. |
| R05 | Az elérhetetlen lépésenkénti mérés, határideje, segédkódja és kizárólagos tesztjei törölve. A régi mentések lépésadatai és PDF-megjelenítése megmaradtak. |
| R06 | A lezárt parserkísérlet külön projektje, probe-jai és tesztmásolatai törölve. Történeti leírása a `parser-migration.md` dokumentumban van. |
| R07 | A PL/pgSQL dokumentum, SELECT-részlet és forráspozíció-kezelés szétválasztva. A teljes törzs UTF-8 bájtjai és offsettérképe dokumentumonként egyszer készülnek. |
| R08 | Külön metódus alkalmazza a tesztjavaslatot, vizsgál egy rutint és ment egy rutint. A mintalekérdezés építése külön, adatbázist nem érő osztályba került. |
| R09 | A csoportosítás/DISTINCT, EXISTS, LEFT JOIN és kulcsbizonyítás feltételei olvashatóbb neveket és érdemi segédmetódusokat kaptak. A szűk alkalmazhatósági feltételek megmaradtak. |
| R10 | A metaadat-elemzés egyszer parse-olja a dokumentumot, abból gyűjti a fizikai táblákat. Nem generál teljes SQL-javaslatcsomagot pusztán a hivatkozásokért. |
| R11 | A tervkártyák és változástörténetek külön megjelenítési pillanatképben egyszer készülnek el. A gráf állandó színei fagyasztott, újrahasznált ecsetek. |
| R12 | A mentés a már betöltött előzménylistát az új bejegyzéssel bővíti. Az első betöltés, mappaváltás és kézi frissítés továbbra is teljes beolvasás. |
| R13 | Strukturált naplókörnyezet: műveletazonosító, fázis, eltelt idő, időkorlát, mérési kör, rutinoldalon teszteset/SELECT sorszám; alkalmazásverzió. SQL és paraméterérték nem kerül a naplóba. |
| R14 | Külön formázó commit: tömör auto-propertyk, tagolt XAML, javított behúzás. Az elvárt stílus a `code-style.md` dokumentumban szerepel. |
| R15 | Megszakításellenőrzés a szabályok és összevont átírási lépések között, a token továbbadásával a SQL-, offline- és rutinfolyamatból. |
| R16 | Új bekötési és regressziós tesztek; a CI modulonkénti minimumlefedettséget is ellenőriz. A kapcsolatváltás és késői eredmény meglévő tesztjei megmaradtak. |

## Megőrzött korlátok

Az eredményellenőrzés sorokat és ismétlődéseket hasonlít össze; nem általános ekvivalenciabizonyítás és nem sorrendellenőrzés. A mintakeresés korlátos, így nem garantál találatot. Egyetlen natív parserhívás futása közben a megszakítás nem azonnali.

Mentés előtt továbbra is ellenőrizzük a friss rutinverziót, a teszt kéréslenyomatát és a metaadatokat. A tranzakció és a bizonytalan COMMIT külön kezelése megmaradt. A helyi Linuxos futtatás nem helyettesíti a Windowsos és élő PostgreSQL-teszteket.

## Lefedettségi minimumok

A CI `52172903030` futásának kiinduló mérései alapján, kis tartalékkal: Core 92% sor / 75% ág; Infrastructure 91% sor / 82% ág a Linuxos, élő DB-s tesztben; Desktop 84% sor / 74% ág a Windowsos tesztben. Hiányzó modulriport szintén hibát okoz. Ezek alsó korlátok, nem bizonyítják a bekötések helyességét; ezt célzott tesztek vizsgálják.
