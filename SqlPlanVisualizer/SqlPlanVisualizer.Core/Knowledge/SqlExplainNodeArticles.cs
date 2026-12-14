using SqlPlanVisualizer.Core.Visualization;

namespace SqlPlanVisualizer.Core.Knowledge;

/// <summary>Gyakori tervműveletek közérthető leírása; a rövid tervkártyák szövegét nem bővíti.</summary>
internal static class SqlExplainNodeArticles
{
    // A meglévő műveletismertetők kiegészítéseihez ellenőrzött PostgreSQL-források:
    // https://www.postgresql.org/docs/16/using-explain.html
    // https://www.postgresql.org/docs/16/sql-explain.html
    // https://www.postgresql.org/docs/16/planner-optimizer.html
    // https://www.postgresql.org/docs/16/indexes-index-only-scans.html
    // https://www.postgresql.org/docs/16/indexes-bitmap-scans.html
    // https://www.postgresql.org/docs/16/indexes-ordering.html
    // https://www.postgresql.org/docs/16/how-parallel-query-works.html
    // https://www.postgresql.org/docs/16/runtime-config-resource.html
    // https://www.postgresql.org/docs/16/runtime-config-query.html
    public static IReadOnlyList<SqlKnowledgeArticle> All { get; } = Array.AsReadOnly(new[]
    {
        Article("seq-scan", "Seq Scan", "Seq Scan – a tábla sorainak beolvasása",
            "A teljes beolvasás nem önmagában hiba. Kis táblán vagy sok szükséges sornál kedvezőbb lehet az indexnél.",
            "Úgy képzeld el, mint egy lista átnézését", "Egy rendeléslistán sorban végighaladsz, és kiválasztod a fizetett rendeléseket. A Seq Scan hasonlóan a táblát olvassa, és a Filter feltételével szűrhet. Ha egy felette álló művelet már elegendő sort kapott, a beolvasás korábban véget is érhet. A neve ezért a hozzáférés módját mondja el, nem azt, hogy minden futásban az utolsó sorig jutott.",
            "Mit mondanak a soradatok?", "Ha Actual Rows = 20 és Rows Removed by Filter = 980, akkor egy végrehajtásban körülbelül ezer sorból húsz jutott tovább. Az Actual Rows tehát nem az összes megvizsgált sor. Az Actual Loops az ismétlések száma; több ismétlésnél a soradatok átlagok. A becslés és mérés eltérését, valamint a [beolvasási mód választását](concept:scan-choice) együtt érdemes értékelni."),

        Article("index-scan", "Index Scan", "Index Scan – keresés indexen keresztül",
            "Az index használata nem bizonyít gyorsulást. Sok szétszórt találat kiolvasása többe kerülhet, mint egy teljes táblabejárás.",
            "Keresés a tartalomjegyzékben", "Az index a könyv tartalomjegyzékéhez hasonlóan segít megtalálni, hol érdemes olvasni. A customer_id = 42 feltételnél a keresés az adott ügyfél rendeléseihez juthat, majd a táblából kiolvassa a szükséges adatokat. Egy megfelelő [B-fa index](concept:btree) a kért sorrendet is adhatja, így külön Sort nélkül kaphatjuk például a legújabb rendeléseket.",
            "Index Cond és Filter", "Az Index Name megmutatja a használt indexet, az Index Cond pedig azt, milyen feltétel szűkítette az indexkeresést. A Filter további, utólagos feltétel lehet. Ha az index ügyfélre keres, de az állapotot csak utána ellenőrizzük, sok beolvasott rendelés kieshet. A mért sorok, a kiszűrt sorok és a [Buffers](concept:buffers) együtt mutatják, mennyi munkával jött létre a találat."),

        Article("index-only-scan", "Index Only Scan", "Index Only Scan – adatok kiolvasása az indexből",
            "Az Only elnevezés nem ígér nulla táblaolvasást: ezt a Heap Fetches értéke alapján ellenőrizd.",
            "Amikor a tartalomjegyzékben is ott az adat", "Ha csak az ügyfél azonosítója és a rendelés dátuma kell, és mindkettő elérhető a megfelelő indexben, az adatértékeket nem szükséges minden esetben a táblából kiolvasni. A PostgreSQL-nek azonban azt is ellenőriznie kell, hogy a sor látható-e az aktuális lekérdezés számára. Ehhez a láthatósági térkép segíthet, de bizonyos soroknál továbbra is szükséges a tábla felkeresése.",
            "A fontos számláló: Heap Fetches", "A Heap Fetches = 0 azt jelzi, hogy ezen a futáson nem kellett ilyen sorláthatósági ellenőrzésért a táblát felkeresni. Nagyobb érték gyakran változó adatoknál természetes lehet. Nem a node nevéből, hanem a tényleges olvasásokból és időből ítélünk. A karbantartás és a láthatósági térkép szerepét az [indexből történő olvasás](concept:index-only) részletesebb példái mutatják."),

        Article("bitmap-index-scan", "Bitmap Index Scan", "Bitmap Index Scan – találati helyek összegyűjtése",
            "Ez a lépés találati helyeket készít elő; a ténylegesen továbbadott táblasorokat a Bitmap Heap Scan mutatja.",
            "Előbb kijelöljük, hol vannak a találatok", "Képzeld el, hogy egy nagy rendeléslistán bejelölöd az érdekes sorok helyét, és csak utána lapozol hozzájuk. A Bitmap Index Scan az Index Cond alapján ilyen találati térképet épít. Több index térképe BitmapAnd segítségével metszhető, BitmapOr segítségével egyesíthető. Például két külön index támogathatja az ügyfélre és rendelési állapotra megadott feltételeket.",
            "Hogyan folytatódik a terv?", "A következő [Bitmap Heap Scan](concept:explain-node-bitmap-heap-scan) olvassa be a kijelölt helyekhez tartozó adatlapokat és ellenőrzi a sorokat. Itt az Actual Rows a megtalált lehetséges sorhelyekről ad információt, nem a teljes lekérdezés végső találatszámáról. A lapok szerinti olvasás nem őrzi meg az index kulcsainak sorrendjét, ezért ORDER BY esetén egy külön rendezés is szükségessé válhat."),

        Article("bitmap-heap-scan", "Bitmap Heap Scan", "Bitmap Heap Scan – a kijelölt adatlapok beolvasása",
            "A Recheck Cond megjelenése önmagában nem baj. A tényleges újraellenőrzések és eldobott sorok mennyisége számít.",
            "Az egy helyre eső találatok együtt érkeznek", "Egy adatlap több táblasort tartalmaz. A Bitmap Heap Scan az előzőleg összegyűjtött találati helyek alapján lapokat olvas, így ugyanannak a lapnak több érdekes sorát együtt érheti el. Ez köztes megoldás lehet a néhány sorra célzó Index Scan és a teljes táblát olvasó Seq Scan között. Sok érintett lapnál azonban csökkenhet az előnye.",
            "Exact, lossy és újraellenőrzés", "A Heap Blocks: exact pontos sorhelyeket tartalmazó lapokra utal. Lossy esetben csak a lap van kijelölve, ezért több sort kell újra megvizsgálni. A Rows Removed by Index Recheck az így elvetett jelölteket mutatja; a Rows Removed by Filter külön, további szűréshez tartozik. A [bitmap újraellenőrzésről](concept:bitmap-recheck) szóló témánál példákon is összehasonlíthatod ezeket a helyzeteket."),

        Article("nested-loop", "Nested Loop", "Nested Loop – ismételt keresés a másik oldalon",
            "Kevés külső sor és gyors belső keresés mellett ez kifejezetten jó választás lehet; sok ismétlésnél vizsgáld a belső munkát.",
            "Ügyfelenként megkeressük a rendeléseket", "A külső bemenetből érkező minden ügyfélhez lefut a belső oldali keresés. Ha öt ügyfél kell, és egy index gyorsan megtalálja a rendeléseiket, ez kevés célzott munkát jelenthet. Ha viszont több százezer ügyfélhez minden alkalommal sok sort kell átnézni, az ismétlés költsége felhalmozódik. Az SQL JOIN sorrendje nem feltétlenül azonos a tervben választott külső és belső oldallal.",
            "A Loops itt különösen beszédes", "A belső művelet Actual Loops értéke megmutatja, hányszor futott. Például az átlagosan rövid keresés tízezerszer ismételve már jelentős munkát végezhet. Az Actual Rows és a mért idő több futásnál futásonkénti átlag; a [ciklusok és idők](concept:loops-time) értelmezése ezért fontos. A Join Filter és az ott eldobott párok további költséget jelezhetnek."),

        Article("hash-join", "Hash Join", "Hash Join – kapcsolás hash táblával",
            "Nem minden JOIN-hoz használható, és a segédtábla felépítésének, illetve esetleges lemezhasználatának is van költsége.",
            "Egy gyorsan kereshető segédlista", "Az egyik bemenetből a [Hash](concept:explain-node-hash) művelet segédtáblát épít a kapcsolókulcs szerint. Ezután a másik oldal soraihoz ebben keresi az egyező kulcsokat. Például a rendelések ügyfélazonosítóihoz így találhatja meg az ügyfél adatait. Sok sor egyenlőségen alapuló összekapcsolásánál hasznos lehet; a bemeneteknek nem kell előre rendezettnek lenniük.",
            "Kapcsolási feltétel és kapcsolástípus", "A Hash Cond mutatja a hash alapú egyezés feltételét. A Join Type ettől külön azt írja le, milyen kapcsolás történik, például Inner vagy Left; a Hash Join név önmagában ezt nem dönti el. Az esetleges Join Filter további párokat vethet el. A gyermek Hash sor- és memóriaadataival együtt vizsgáld, hogy a segédtábla mérete vagy a becslési eltérés okoz-e sok munkát."),

        Article("merge-join", "Merge Join", "Merge Join – rendezett sorozatok összekapcsolása",
            "Az előzetes rendezés költsége is a lekérdezés része. A Merge Join nem jelent automatikusan rendezett végső SQL-eredményt.",
            "Két névsor összefésülése", "Ha az ügyfelek és a rendelések is ügyfélazonosító szerint érkeznek, a Merge Join a két rendezett sorozatban együtt haladva keresi az egyezéseket. Az azonos kulcsú sorokból elkészíti a megfelelő párokat. A szükséges sorrendet index vagy külön Sort is biztosíthatja. Ez nagyobb, már rendezett bemenetek esetén is jól működhet.",
            "Mit érdemes mellette megnézni?", "A Merge Cond a párosítás feltétele. Nézd meg mindkét gyermekágat: ha nagy rendezések előzik meg a kapcsolást, azok ideje és lemezhasználata is számít. Azonos kulcs ismétlődésekor sok eredménypár születhet, tehát a kapcsolás nem egyszerűen két lista összeragasztása. A [JOIN és a sorok többszöröződése](concept:join) ezt a különbséget mutatja be. A végső sorrendet mindig ORDER BY írja elő."),

        Article("hash", "Hash", "Hash – segédtábla építése a kapcsoláshoz",
            "A Hash és a Hash Join két külön lépés: az egyik előkészíti a kereshető adatokat, a másik ezekkel párosít.",
            "Előkészítés sok későbbi kereséshez", "A Hash beolvassa a gyermekművelet sorait, és a kapcsolókulcs alapján rendszerezi őket egy segédtáblában. Olyan, mintha az ügyfeleket előbb azonosító szerint rekeszekbe rendeznénk, hogy később gyorsan megkeressük őket. Ez előzetes munkát igényel akkor is, ha a felette levő Hash Join végül csak kevés sort ad tovább. A Hash nem GROUP BY összesítés.",
            "Memória, rekeszek és kötegek", "A Buckets a hash rekeszeiről, a Batches a feldolgozás kötegeiről ad információt; JSON-ban ezek neve Hash Buckets és Hash Batches. Több köteg esetén a művelet nem egyetlen memóriabeli egységként dolgozik; az ideiglenes olvasási és írási adatok segítenek megérteni a lemezmunkát. A Memory Usage vagy JSON-ban Peak Memory Usage a memóriaigényről tájékoztat. A [hash memóriahasználat](concept:hash-memory) témában találsz összehasonlító példákat."),

        Article("sort", "Sort", "Sort – a sorok rendezése",
            "A rendezés gyakran szükséges feladat. A költségét a bemeneti sorok száma, szélessége, a rendelkezésre álló memória és a módszer alakítja.",
            "Nem mindig a képernyő sorrendje miatt kell", "Az ORDER BY amount DESC rendezést kérhet az összeg alapján. Sort azonban egy későbbi Merge Join vagy csoportosítás bemenetét is előkészítheti. A Sort Key mutatja a rendezési kifejezéseket és irányokat. A művelet általában előbb beolvassa a szükséges bemenetet, és csak utána kezdi a rendezett sorok továbbadását; emiatt az első sorra is várni kellhet.",
            "Memóriában vagy lemezen dolgozott?", "A Sort Method például quicksort, top-N heapsort vagy external merge lehet. A Sort Space Type és Sort Space Used jelzi a tárolás helyét és méretét. A top-N módszer kevés kimenethez kisebb segédszerkezetet tarthat, de ettől még sok bemeneti sort vizsgálhat. Ha a [rendezés lemezt használ](concept:sort-memory), először a szükséges adatmennyiséget és a teljes futásidőt érdemes megnézni."),

        Article("incremental-sort", "Incremental Sort", "Incremental Sort – részben rendezett sorok tovább rendezése",
            "A részleges rendezettség hasznos lehet, de néhány nagy csoport vagy a találatok lassú beolvasása mellett nem garantál gyors futást.",
            "A rendezés eleje már készen van", "Tegyük fel, hogy ORDER BY customer_id, order_date kell, és a bemenet már customer_id szerint rendezett. Az Incremental Sort ezt a kész első rendezési lépést használja fel, és az azonos ügyfélhez tartozó csoportokon belül rendezi a dátumokat. Így nem feltétlenül kell egyszerre a teljes eredményt rendeznie, és a korábbi csoportokat hamarabb továbbadhatja.",
            "Sort Key és Presorted Key", "A Sort Key a teljes kért sorrend, a Presorted Key az a kezdet, amelyet a bemenet már biztosít. A csoportokra és rendezési módszerekre vonatkozó adatokból látható, hogyan oszlott meg a munka. Ha a LIMIT csak kevés sort kér, a korai eredmény különösen hasznos lehet. A gyorsulást mégis a teljes [mérés](concept:benchmark) mutatja: a rendezés előtti drága szűrés változatlanul megmaradhat."),

        Article("aggregate", "Aggregate", "Aggregate – összesítés és csoportosítás",
            "Kevés kimeneti sor mögött nagyon sok feldolgozott sor állhat. A COUNT(*) például egyetlen eredménysort adhat egy nagy tábla átolvasása után.",
            "Sorokból darabszám vagy összeg", "A SELECT customer_id, SUM(amount) ... GROUP BY customer_id ügyfelenként egy összesített sort készít. A [GROUP BY](concept:grouping) kijelöli a csoportokat, az összesítő függvények pedig számolnak bennük. A Group Key a csoportosítás oszlopait mutatja. Csoportosítás nélküli COUNT(*) esetén egyetlen összesítés készül, így Group Key sem feltétlenül szerepel.",
            "Egy művelet több megjelenési formája", "JSON tervben a Node Type lehet Aggregate, miközben a Strategy Plain, Sorted vagy Hashed. A szöveges tervben ezekhez gyakran Aggregate, GroupAggregate és HashAggregate nevek tartoznak. A Sorted rendezett csoportokat dolgoz fel, a Hashed hash alapú csoportkezelést használ. Ezért a nevet és a Strategy mezőt együtt olvasd; a becsült csoportszám, memória és lemezhasználat is segít megítélni a munkát."),

        Article("limit", "Limit", "Limit – a visszaadott sorok számának korlátozása",
            "A LIMIT 10 nem jelenti azt, hogy a lekérdezés összesen tíz sort olvasott vagy dolgozott fel.",
            "Amikor már elegendő találat érkezett", "A Limit csak a kért mennyiséget adja tovább. Ha egy megfelelő index eleve a legújabb rendelésekkel kezdi az olvasást, ORDER BY order_date DESC LIMIT 10 esetén hamar megállhat az alatta levő keresés. Ha viszont előbb sok sort kell rendezni, az alsó Sort ennek jelentős részét már elvégezte, mire a Limit átveszi az első találatokat.",
            "Az alatta levő ág árulja el a megtakarítást", "Hasonlítsd össze a Limit és a gyermekműveletek mért sorszámait. Egy tízsoros eredmény alatt százezres beolvasás is látszódhat. OFFSET esetén az átugrott sorokat is elő kell állítani, ezért a távoli oldalak drágábbak lehetnek. ORDER BY nélkül nincs rögzítve, melyik tíz sor érkezik; egyedi rendezési kulcs mellett az ismételt lapozás is kiszámíthatóbb. Erről a [lapozásnál](concept:pagination) olvashatsz tovább."),

        Article("materialize", "Materialize", "Materialize – köztes sorok megőrzése újraolvasáshoz",
            "Ez egy futáson belüli segédlépés, nem tartós tábla és nem materializált nézet. Sok megőrzött sor memória- vagy lemezmunkát jelenthet.",
            "Egyszer előállítani, többször felhasználni", "Egy Nested Loop belső oldalára ugyanaz a rövid lista több alkalommal is szükséges lehet. A Materialize megőrzi a már előállított sorokat, így a következő körben nem kell a teljes gyermekág munkáját megismételni. A sorok tárolása a fogyasztás során történhet; a neve nem jelenti feltétlenül azt, hogy minden adatot előre, egyetlen lépésben készít el.",
            "Az ismétlések összevetése", "Ha a Materialize Loops értéke nagy, de az alatta levő beolvasás csak egyszer futott, az újrahasználat jól látható. A megőrzött eredmény mérete és az ideiglenes olvasás vagy írás jelzi az árát. A [CTE materializálása](concept:cte) rokon elképzelés, de nem minden MATERIALIZED CTE jelenik meg Materialize node-ként: a CTE Scan külön név a tervben."),

        Article("gather", "Gather", "Gather és Gather Merge – párhuzamos eredmények összegyűjtése",
            "Több folyamat nem jelent arányosan gyorsabb futást. Az indítás, az adatátadás és a végső összegyűjtés is időbe kerül.",
            "Többen dolgoznak ugyanazon a részfeladaton", "A Gather alatti tervrészen több adatbázisfolyamat dolgozhat. Az eredményeiket a vezető folyamat összegyűjti, és továbbadja a terv többi részének; közben maga is részt vehet a párhuzamos munkában. A Workers Planned a tervezett, a Workers Launched a ténylegesen elindult segédfolyamatok számát mutatja. A két érték eltérhet, például ha nincs elegendő szabad worker.",
            "A Gather Merge a sorrendet is megőrzi", "A sima Gather nem őrzi meg a beérkező sorozatok sorrendjét. A Gather Merge ezzel szemben külön-külön rendezett bemeneteket fésül össze rendezett eredménnyé. Vizsgáld meg a worker-részleteket és a [párhuzamos munkamegosztást](concept:parallel-workers): ha az egyik folyamat végzi a munka nagy részét, a többi kevésbé segít. A párhuzamos ágak ideje nem adható egyszerűen össze a teljes eltelt idő meghatározásához.")
    });

    private static SqlKnowledgeArticle Article(string id, string nodeType, string title, string caution,
        string firstTitle, string firstText, string secondTitle, string secondText) =>
        new("explain-node-" + id, title, SqlKnowledgeCatalog.ExplainNodes, PlanOperatorGuide.For(nodeType).What, caution)
        { Sections = Array.AsReadOnly(new[] { new KnowledgeSection(firstTitle, firstText), new KnowledgeSection(secondTitle, secondText) }) };
}
