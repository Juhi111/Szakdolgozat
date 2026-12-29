namespace SqlPlanVisualizer.Core.Visualization;

public sealed record PlanOperatorSummary(string What, string WhenGood, string WhenSlow);

public static class PlanOperatorGuide
{
    public static string RowMeaning(string type) => type switch
    {
        "BitmapAnd" or "BitmapOr" => "Ez a lépés találati helyeket kapcsol össze, nem táblasorokat ad tovább. A PostgreSQL itt 0 mért sort mutat akkor is, ha vannak találatok; a beolvasott sorokat a Bitmap Heap Scan lépésnél látod.",
        "Bitmap Index Scan" => "Itt az indexben talált lehetséges sorhelyek száma látszik. A Bitmap Heap Scan olvassa be és ellenőrzi őket, ezért a végül továbbadott sorok száma kisebb is lehet.",
        _ => "A sorok száma azt mutatja, mennyit ad tovább ez a lépés, nem azt, hány sort kellett átnéznie. Több végrehajtás esetén a mért sorszám egy végrehajtás átlaga."
    };

    /// <summary>A műveletfajta rövid ismertetője, nem az adott futás minősítése.</summary>
    public static PlanOperatorSummary For(string type) => Entry(type).Summary;
    public static string Describe(string type) => Entry(type).Short;

    private sealed record Guide(string Short, PlanOperatorSummary Summary);
    private static Guide Entry(string type) => (type.StartsWith("Parallel ", StringComparison.Ordinal) ? type[9..] : type) switch
    {
        "Seq Scan" => new("Sorban átolvassa a táblát. Nagy táblán, kevés találat keresésekor sok felesleges sort is megvizsgálhat. Kis táblán vagy sok találatnál viszont jó választás lehet.", new("Sorban átolvassa a táblát, és kiválasztja a feltételnek megfelelő sorokat.",
            "Kis táblán, vagy ha a sorok nagy része kell: egy összefüggő olvasás hatékony lehet.",
            "Nagy táblán, kevés találat keresésekor sok olyan sort is átnéz, amelyre nincs szükség.")),
        "Index Scan" => new("Index segítségével keresi meg a sorokat, majd a táblából olvassa ki a szükséges adatokat.", new("Az indexben megkeresi a találatokat, majd a táblából kiolvassa a hozzájuk tartozó adatokat.",
            "Kevés találatnál célzottan keres. Megfelelő index esetén a kért sorrendet is külön rendezés nélkül adhatja.",
            "Sok, egymástól távol tárolt találatnál a tábla ismételt felkeresése sok olvasást okozhat.")),
        "Index Only Scan" => new("Az indexből is kiolvashatja a kért adatokat. A láthatóság ellenőrzéséhez időnként a táblát is fel kell keresnie.", new("A kért adatokat az indexből olvassa ki; egyes sorok ellenőrzéséhez a táblát is felkeresheti.",
            "Ha minden szükséges oszlop benne van az indexben, és kevés külön táblaolvasás kell, sok munkát megtakaríthat.",
            "Gyakran változó adatoknál több táblaolvasásra lehet szükség, ezért kisebb lehet az előnye.")),
        "Bitmap Index Scan" => new("Az index alapján összegyűjti a lehetséges találatok helyét; a kapcsolódó Bitmap Heap Scan olvassa be a táblát.", new("Az index alapján összegyűjti a lehetséges találatok helyét. Magukat a sorokat a Bitmap Heap Scan olvassa be.",
            "Több találat helyét előre összegyűjtve lehetővé teszi a tábla rendezettebb olvasását. Más index találataival is összekapcsolható.",
            "Nagyon sok találatnál a lista összeállítása is sok munka; néhány találathoz egyszerű Index Scan is elég lehet.")),
        "Bitmap Heap Scan" => new("Az indexszel megkeresett találatokhoz tartozó adatlapokat olvassa be, helyük szerinti sorrendben. Így nagy táblán, kevés érintett adatlapnál sok felesleges olvasást kerülhet el.", new("Az indexszel kijelölt adatlapokat olvassa be, helyük szerinti sorrendben. Egy adatlap több táblasort tartalmaz.",
            "Ha a nagy táblának csak egy része érintett, sok felesleges olvasást elkerül. Az egy lapra eső találatokat együtt olvassa.",
            "Ha szinte minden adatlap kell, csökken az előnye. Sok utólag elvetett találat további ellenőrzést és olvasást jelent.")),
        "BitmapAnd" => new("Több index találataiból csak a közös találatok helyét tartja meg.", new("Több index találataiból csak a közös találatok helyét tartja meg.",
            "Több külön feltétel együtt jól leszűkítheti, mely adatlapokat kell később beolvasni.",
            "Ha az indexek külön-külön rengeteg találatot adnak, ezek összegyűjtése és összevetése is sok munka lehet.")),
        "BitmapOr" => new("Több index találatait összegyűjti: az is megfelel, ami bármelyik feltételhez tartozik.", new("Több index találatait összegyűjti: az is megfelel, ami bármelyik feltételhez tartozik.",
            "Több vagy-feltételnél is kihasználhatja az indexeket, így nem feltétlenül kell az egész táblát átolvasni.",
            "Sok találati hely esetén a későbbi olvasás már a tábla nagy részét érintheti.")),
        "Nested Loop" => new("A külső bemenet soraihoz ismételten meghívja a belső oldalt. Kevés külső sor és hatékony belső keresés mellett jó választás lehet.", new("Az egyik oldal minden sorához megkeresi a hozzá tartozó sorokat a másik oldalon.",
            "Kevés kiinduló sornál és gyors, például indexelt belső keresésnél célzott és hatékony lehet.",
            "Sok kiinduló sornál ugyanaz a belső munka nagyon sokszor ismétlődhet. Index nélküli belső keresésnél ez különösen drága lehet.")),
        "Hash" => new("Az egyik bemenet soraiból hash táblát készít a kapcsoláshoz.", new("Az egyik oldal soraiból gyorsan kereshető segédtáblát készít a kapcsoláshoz.",
            "Ha a következő kapcsolás sok egyezést keres, a segédtábla gyorsabbá teheti a kereséseket.",
            "A segédtáblát előbb fel kell építeni. Ha nem fér el a memóriában, további lemezmunka is szükséges lehet.")),
        "Hash Join" => new("Hash táblában keresi az egyező kapcsolókulcsokat. A csomópont Join Type mezője mutatja a kapcsolás pontos változatát.", new("A kapcsolódó sorokat egy előre elkészített, gyorsan kereshető segédtáblában keresi meg.",
            "Sok sor egyenlőségen alapuló összekapcsolásánál hasznos lehet; nem kell hozzá rendezett bemenet.",
            "A segédtábla felépítése időbe kerül. Túl nagy bemenetnél a memórián kívül a lemezt is használhatja.")),
        "Merge Join" => new("A kapcsolókulcs szerint rendezett bemeneteket együtt haladva kapcsolja össze.", new("Két, a kapcsolókulcs szerint rendezett sorozaton együtt haladva keresi az egyezéseket.",
            "Nagy, már rendezett bemeneteken folyamatosan tud haladni, ismételt keresések nélkül.",
            "Ha előbb mindkét oldalt rendezni kell, ez sok munkát adhat hozzá a kapcsoláshoz.")),
        "Sort" => new("A rendezési kulcs szerint rendezi a sorokat. A módszer és a memória- vagy lemezhasználat a részletes tervadatokban látható.", new("A megadott oszlopok szerint sorrendbe teszi a sorokat.",
            "Ha rendezett eredmény kell, vagy a következő művelet rendezett sorokkal tud dolgozni.",
            "Sok vagy széles sor rendezése sok memóriát igényelhet. Ha az adatok lemezre kerülnek, a rendezés lassabb lehet.")),
        "Incremental Sort" => new("A már részben rendezett bemenetet kisebb csoportokban rendezi tovább.", new("A bemenet már részben rendezett; csak az azonos kezdetű csoportokon belül rendezi tovább a sorokat.",
            "Sok kisebb csoportnál kevesebb adatot kell egyszerre rendeznie, és hamarabb adhatja az első sorokat.",
            "Néhány nagyon nagy csoportnál sok rendezési munka marad. A megfelelő sorok felkutatása a rendezés előtt is lehet lassú.")),
        "Aggregate" => new("Összesített értékeket számít. A Strategy és Group Key mezők mutatják a csoportosítás módját.", new("Összesítést számol, például darabszámot, összeget vagy csoportonkénti átlagot.",
            "Ha sok sorból egy rövidebb összefoglalóra van szükség.",
            "Sok bemeneti sor vagy nagyon sok külön csoport feldolgozása idő- és memóriaigényes lehet.")),
        "Limit" => new("Csak a kért számú sort továbbítja. Emiatt az alatta lévő műveletek a teljes bemenet feldolgozása előtt leállhatnak.", new("Csak a kért mennyiségű sort engedi tovább, például az első tíz találatot.",
            "Ha a megfelelő sorok gyorsan előállnak, az alatta lévő műveletek korábban leállhatnak.",
            "Egy előtte szükséges nagy rendezést nem feltétlenül spórol meg. Nagy OFFSET esetén sok sort kell előbb átlépni.")),
        "Unique" => new("Eltávolítja az ismétlődő sorokat a rendezett bemenetből.", new("A már rendezett sorokból eltávolítja az ismétlődéseket.",
            "Ha egyedi találatok kellenek, és a bemenet már megfelelő sorrendben érkezik.",
            "Ha előtte sok sort kell rendezni, az költséges lehet. Ha a sorok eleve egyediek, az ismétlések szűrése fölösleges munka lehet.")),
        "Gather" => new("Összegyűjti a párhuzamos feldolgozás sorait. A Gather Merge a bemenetek rendezését is megőrzi.", new("Összegyűjti a párhuzamosan dolgozó folyamatok által előállított sorokat.",
            "Nagyobb feladatnál több folyamat együtt dolgozhat az eredményen.",
            "Kevés munkánál a folyamatok indítása és az eredmények átadása többe kerülhet, mint amennyit nyerünk.")),
        "Gather Merge" => new("Összegyűjti a párhuzamos feldolgozás sorait. A Gather Merge a bemenetek rendezését is megőrzi.", new("Összefésüli a párhuzamosan dolgozó folyamatok rendezett eredményeit, megtartva a kért sorrendet.",
            "Ha a feldolgozás megosztható, és az eredményre rendezett formában van szükség.",
            "Az indítás, az eredmények átadása és összefésülése is munka; kisebb feladatnál ez aránytalan lehet.")),
        "Materialize" => new("Megőrzi a bemenet sorait, hogy ismételt olvasáskor ne kelljen újra előállítani őket.", new("Eltárolja egy részfeladat sorait, hogy később újra fel lehessen használni őket.",
            "Ha ugyanazt az eredményt többször kell olvasni, elkerülheti az ismételt előállítását.",
            "Nagy köztes eredmény tárolása sok memóriát, esetleg lemezhasználatot igényelhet.")),
        "Memoize" => new("Eltárolja a korábbi paraméterértékekhez tartozó eredményeket, így ismételt kereséskor felhasználhatja őket.", new("Megjegyzi a korábbi keresések eredményét, és azonos keresési értéknél újra felhasználja.",
            "Ha például kapcsolás közben ugyanazt az ügyfelet vagy terméket sokszor kell megkeresni.",
            "Ha szinte minden keresési érték új, kevés eredmény használható fel újra; a tárolásnak így kisebb az előnye.")),
        "Append" => new("Több bemenet eredményét egyesíti. A Merge Append rendezett bemenetekből rendezett eredményt ad.", new("Több részlekérdezés vagy táblarész sorait adja tovább egy közös eredményként.",
            "Például UNION ALL vagy több táblarész olvasása esetén összegyűjti az eredményeket külön ismétlésszűrés nélkül.",
            "Ha sok szükségtelen ágat is fel kell dolgoznia, azok munkája összeadódik.")),
        "Merge Append" => new("Több bemenet eredményét egyesíti. A Merge Append rendezett bemenetekből rendezett eredményt ad.", new("Több már rendezett bemenetet egyetlen rendezett sorozattá fésül össze.",
            "Megőrizheti például több táblarészből érkező sorok sorrendjét egy nagy, utólagos rendezés nélkül.",
            "Sok bemenet kezelése többletmunka. Ha az ágak előzetes rendezést igényelnek, annak az ideje is hozzáadódik.")),
        "WindowAgg" => new("A sorok megtartása mellett ablakfüggvényeket számít, például sorszámot vagy csoporton belüli összeget.", new("A sorok megtartásával számol például sorszámot, futó összeget vagy csoporton belüli helyezést.",
            "Ha minden eredeti sor mellett csoporthoz vagy sorrendhez kapcsolódó értékre is szükség van.",
            "Nagy csoportoknál sok sort kell rendezni vagy megőrizni a számításhoz.")),
        "CTE Scan" => new("Egy köztes lekérdezési eredmény sorait olvassa és szükség esetén szűri.", new("Egy korábban előállított, névvel ellátott részlekérdezés eredményét olvassa.",
            "Ha ugyanazt a köztes eredményt több helyen is használjuk, elég lehet egyszer előállítani.",
            "Ha a köztes eredmény nagy, de később csak kevés sor kell belőle, sok fölösleges adat keletkezhet.")),
        "Subquery Scan" => new("Egy köztes lekérdezési eredmény sorait olvassa és szükség esetén szűri.", new("Egy beágyazott lekérdezés sorait olvassa, és szükség esetén tovább szűri őket.",
            "A részlekérdezés eredményét a külső lekérdezés számára használható formában adja tovább.",
            "Ha a részlekérdezés túl sok sort állít elő, amelyeket csak később szűrünk ki, sok fölösleges munka maradhat.")),
        "Result" => new("Kifejezéseket értékel ki, vagy egyszer ellenőrizhető feltételt vizsgál.", new("Kifejezéseket számol ki, vagy olyan feltételt ellenőriz, amelyet nem kell minden táblasornál újra vizsgálni.",
            "Egyszerű értékek előállítására, illetve a fölösleges további munka korai kihagyására használható.",
            "A mögötte lévő drága függvények vagy számítások lassíthatnak; maga a Result elnevezés nem jelez problémát.")),
        _ => new("Ehhez a művelethez még nincs külön oktató magyarázat. Az alábbi tervadatok és a kapcsolódó találatok segítenek az értelmezésében.", new("Ehhez a műveletfajtához még nincs külön rövid ismertető.",
            "Az előnye a végzett feladattól és az alatta lévő műveletektől függ.",
            "A neve alapján nem állapítható meg, hogy ez a lépés lassítja-e a lekérdezést."))
    };

}
