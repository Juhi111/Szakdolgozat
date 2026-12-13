namespace SqlPlanVisualizer.Core.Knowledge;

/// <summary>A tudástári cikkek kifejtése; az optimalizálási kártyák rövid szövegeitől elkülönítve.</summary>
internal static class SqlBasicKnowledgeSections
{
    public static IReadOnlyList<KnowledgeSection> For(string id) => id switch
    {
        "select" => Sections(
            "A lekérdezés részei", "A SELECT name, amount FROM orders WHERE amount > 100 példában az orders a forrás, a feltétel kiválasztja a sorokat, a kimeneti lista pedig két oszlopot tart meg. A SELECT önmagában nem szünteti meg az ismétlődéseket: ha két rendelés ugyanazokat az értékeket tartalmazza, mindkettő megjelenhet.",
            "Jelentés és végrehajtás", "Az SQL azt írja le, milyen eredményt szeretnél. Az adatbázis ehhez [végrehajtási tervet](concept:plan) választ; a szöveg sorrendje nem kötelező fizikai munkasorrend. A sorok megjelenési sorrendjét külön ORDER BY írja elő, az oszlopok sorrendjét pedig a kimeneti lista határozza meg."),
        "predicate" => Sections(
            "Melyik sor marad meg?", "Az amount > 100 igaz a 150-es összegnél, hamis az 50-esnél, NULL összegnél pedig ismeretlen. WHERE esetén csak az első sor jut tovább. Az AND több feltétel együttes teljesülését, az OR legalább az egyik teljesülését írja elő.",
            "Miért számít átíráskor?", "Azonos eredményt nem csak a szokásos értékekre kell kapni. A [NULL](concept:null), az adattípus és a zárójelezés is része a feltétel jelentésének. Ha például egy OR-ágat elhagyunk, azzal az egyébként megfelelt sorok egy részét is elveszíthetjük."),
        "index" => Sections(
            "Hogyan csökkenti a keresést?", "Egy ügyfélazonosítóra épített indexben a customer_id = 42 feltételhez tartozó bejegyzéseket lehet megkeresni. Ezekből az adatbázis eljuthat a megfelelő táblasorokhoz. Így kevés találatnál nem szükséges minden rendelést megvizsgálni.",
            "Miért nem használjuk mindig?", "Az index olvasása és a táblasorok elérése is munka. Ha a lekérdezés a tábla nagy részét kéri, a folyamatos táblabeolvasás kedvezőbb lehet. A döntéshez a tervező a sorok becsült számát és a költségeket használja; ezért az index létezését a tényleges tervvel együtt érdemes vizsgálni."),
        "btree" => Sections(
            "Rendezett keresési tartomány", "A B-fa kulcsai rendezettek. Az id = 42 egy pontot, az amount >= 100 AND amount < 200 egy tartományt jelöl ki benne. A keresés a gyökértől a megfelelő levélszintig jut, majd a szükséges szomszédos bejegyzéseket olvassa.",
            "Kapcsolat a rendezéssel", "A kulcsok sorrendje bizonyos ORDER BY feltételeket is kiszolgálhat, külön rendező művelet nélkül. Ez csak a megfelelő oszlopok, irányok és összehasonlítási szabályok mellett igaz. Többoszlopos indexnél az oszlopok sorrendje is befolyásolja, mekkora tartományt kell bejárni."),
        "sargable" => Sections(
            "Az oszlop maradjon közvetlenül kereshető", "A created_at::date = DATE '2026-01-15' minden időpont napját vizsgálja. A created_at >= DATE '2026-01-15' AND created_at < DATE '2026-01-16' ugyanazt a napot közvetlen időtartománnyal írhatja le. Az utóbbi feltétel illeszkedhet a nyers időpontokat tároló indexhez.",
            "Lehetőség, nem ígéret", "A közvetlen feltétel csak lehetővé tesz egy keresési módot. Kis táblán, sok találatnál vagy eltérő adattípusú összehasonlításnál más terv lehet kedvezőbb. A [mérés](concept:benchmark) mutatja meg, hogy az adott adatokon lett-e gyakorlati előnye az átírásnak."),
        "expression-index" => Sections(
            "Az átalakított érték tárolása", "Ha gyakran keresünk lower(name) alapján, készülhet index a lower(name) kifejezésre. A kisbetűs értéket az index már tárolja, így egy illeszkedő keresésnek nem kell minden táblasor nevét újra átalakítania.",
            "Illeszkedés és fenntartás", "Az egyszerű name index és a lower(name) index eltérő kulcsot tárol. A keresési kifejezésnek a megfelelő kulcshoz kell illeszkednie. Beszúráskor és érintett módosításkor az indexelt kifejezést is elő kell állítani; ezért a gyorsabb olvasás mellett az írás költségét is figyelembe vesszük."),
        "null" => Sections(
            "Hiányzó érték és összehasonlítás", "A NULL nem nulla és nem üres szöveg. Ha az ár ismeretlen, az ár > 100 és annak tagadása sem válik automatikusan igazzá. A WHERE ezeket a sorokat kihagyja. Ha a hiányzó árú sorok is kellenek, azt külön ár IS NULL feltétellel fejezhetjük ki.",
            "Gyakori következmények", "A COUNT(*) a sorokat, a COUNT(oszlop) a nem NULL oszlopértékeket számolja. A NOT IN belső NULL-ja ismeretlenné teheti a feltételt akkor is, ha nem talált egyező értéket. A [NOT EXISTS](concept:exists) viszont egy megfelelő sor létezését vizsgálja; ezért a kettő nem cserélhető fel feltétel nélkül."),
        "types" => Sections(
            "Ugyanaz a leírt érték, más művelet", "A 10 szám és a '10' szöveg nem ugyanaz a típus. Számként összeadhatók és nagyság szerint rendezhetők az értékek; szövegként más összehasonlítási szabályok érvényesek. A PostgreSQL néha automatikus átalakítást végez, máskor kifejezett CAST vagy :: jelölés szükséges.",
            "Az átalakítás információt is elveszíthet", "A timestamp dátummá alakításakor eltűnik a napszak. Emiatt sok különböző időpont ugyanahhoz a naphoz tartozik, és az egyenlőség visszaalakítása két [időhatárt](concept:range) igényel. Számoknál a pontosság és az értéktartomány is korlátozhatja a biztonságos cserét."),
        "number-limits" => Sections(
            "Egész és közelítő számok", "A smallint, integer és bigint különböző méretű egész számokat tárol. A real és double precision közelítő lebegőpontos típus: egyes tizedes törtek nem ábrázolhatók pontosan. A numeric tizedes pontossággal dolgozik, de a megadott pontosság és skála ennél is korlátot jelenthet.",
            "Miért érinti az egyszerűsítést?", "Az x + 5 = 20 matematikailag átírható x = 15 alakra. A programnak azonban azt is figyelembe kell vennie, hogy az eredeti összeadás előidézhet-e túlcsordulást, vagy a típus kerekíti-e a műveletet. Nem elegendő kizárólag a képletet átrendezni."),
        "range" => Sections(
            "Egy nap pontos leírása", "A január 15-i időpontokat a január 15. 00:00 időponttól a január 16. 00:00 időpont előtti tartomány adja. A kezdőpont beleszámít, a végpont nem. Így a nap bármilyen támogatott pontosságú utolsó időpontja belefér, a következő nap első időpontja pedig kimarad.",
            "Egymáshoz illeszkedő időszakok", "Két szomszédos ilyen tartomány nem fed át és nem hagy rést. A BETWEEN ezzel szemben mindkét határt megtartja. Időzónás időpontnál a helyi naphatár a fontos: az óraátállítás miatt egy helyi nap nem mindig ugyanannyi eltelt órát jelent."),
        "exists" => Sections(
            "Egyetlen igaz vagy hamis válasz", "Az EXISTS (SELECT 1 FROM orders o WHERE o.customer_id = c.id) azt dönti el, van-e rendelése az ügyfélnek. Mindegy, hogy egy vagy száz rendelés illik rá: a külső ügyfélsor ettől még egyszer marad meg. A SELECT 1 itt a szándékot jelzi, nem a rendelések darabszámát adja.",
            "A hiányzó kapcsolat keresése", "A NOT EXISTS a rendelés nélküli ügyfeleket tarthatja meg. Ez gyakran jól illik a feladathoz, ha nincs szükség a rendelés oszlopaira. A tervező használhat félkapcsolást vagy anti kapcsolást is; a végrehajtás fizikai módját nem az EXISTS szó önmagában határozza meg."),
        "join" => Sections(
            "A találatok száma is fontos", "Egy ügyfél és három rendelése INNER JOIN esetén három sorpárt ad. Ha csak az ügyfél neve szerepel a kimenetben, a név háromszor látszik, bár a sorpárok különböznek. Ez nem feltétlenül hiba: a feladat lehet éppen a rendelések felsorolása.",
            "INNER és LEFT JOIN", "Az INNER JOIN csak a megfelelő párokat tartja meg. A LEFT JOIN a pár nélküli bal oldali sort is kiadja, a jobb oldal helyén NULL értékekkel. Egy jobb oldali oszlopra tett WHERE feltétel ezeket később eltávolíthatja; ezért az ON és a WHERE szerepe nem mindig cserélhető fel."),
        "distinct" => Sections(
            "A teljes kimeneti sor egyedisége", "A SELECT DISTINCT customer_id egy sort hagy ügyfelenként. A SELECT DISTINCT customer_id, status viszont minden eltérő ügyfél–állapot párból egyet tart meg. Egy új oszlop felvétele tehát azt is megváltoztathatja, mely sorokat tekintjük ismétlődésnek.",
            "Mikor felesleges?", "Ha a kimenet már tartalmaz egy igazolt egyedi kulcsot, és a kapcsolások sem többszörözik a sorokat, a DISTINCT nem feltétlenül ad új értéket. Egyetlen adatminta ismétlődésmentessége ezt még nem bizonyítja: a séma kényszerei és a lekérdezés felépítése is számít."),
        "keys" => Sections(
            "Az egyediség adatbázis-szabály", "A PRIMARY KEY megakadályozza, hogy két sor ugyanazt a kulcsot kapja, és a kulcs egyetlen része sem lehet NULL. Összetett kulcsnál az oszlopok együttes értéke egyedi; egy-egy részérték ettől még ismétlődhet.",
            "UNIQUE és idegen kulcs", "A UNIQUE alapértelmezésben több NULL értéket is megengedhet; PostgreSQL-ben a NULLS NOT DISTINCT ezt megváltoztathatja. Az idegen kulcs más feladatot old meg: a hivatkozás létezését ellenőrzi. Nem bizonyítja, hogy egy ügyfélhez legfeljebb egy rendelés tartozik."),
        "grouping" => Sections(
            "Sorokból csoportok", "A GROUP BY customer_id ügyfelenként összegyűjti a rendeléseket. A SUM(amount) ezekből ügyfelenként egy összeget készít. A WHERE status = 'paid' előbb csak a fizetett rendeléseket hagyja meg; a HAVING SUM(amount) > 1000 már az elkészült ügyfélcsoportokat szűri.",
            "Melyik feltétel vihető előrébb?", "A customer_id > 100 a csoport kulcsára vonatkozik, ezért az ilyen feltétel bizonyos esetekben már a bemeneti sorokra alkalmazható. Az összegre vagy darabszámra vonatkozó feltételhez viszont a csoport eredménye kell. A korábbi szűrés csak azonos jelentés mellett használható."),
        "window" => Sections(
            "Számítás a sorok megtartásával", "A SUM(amount) OVER (PARTITION BY customer_id) az ügyfél összegét minden hozzá tartozó rendelés mellé odaírhatja. A GROUP BY ezzel szemben egyetlen összesített sort készítene ügyfelenként. Az ablak tehát a számítás környezetét jelöli ki, nem egyesíti automatikusan a sorokat.",
            "Sorszámozás és döntetlenek", "A ROW_NUMBER() OVER (PARTITION BY customer_id ORDER BY created_at DESC, id DESC) sorszámozhatja az ügyfél rendeléseit. Az id második rendezési kulcs eldönti az azonos időpontú sorok sorrendjét is. Ha ilyen döntés nincs megadva, eltérő, de azonos rendezési értékű sorok közül nem rögzített, melyik lesz az első."),
        "cte" => Sections(
            "Olvasható részfeladatok", "A WITH sales AS (...) SELECT ... FROM sales egy köztes lekérdezésnek ad nevet. Ez segít különválasztani például a rendelési tételek összesítését és az ügyféladatokkal való összekapcsolást. A név önmagában nem jelent külön, tartósan tárolt táblát.",
            "Egybeépítés vagy külön eredmény", "A PostgreSQL a megfelelő SELECT alapú CTE-t beépítheti a külső lekérdezésbe, vagy külön eredményt készíthet belőle. A MATERIALIZED az utóbbit kéri. Ezzel elkerülhető az ismételt számítás, ugyanakkor a külső szűrés nem feltétlenül jut el a belső tábláig. A jó választás a felhasználásoktól és az adatmennyiségtől függ."),
        "collation" => Sections(
            "Mit jelent két szöveg összehasonlítása?", "A szöveges sorrend nem feltétlenül a karakterkódok egyszerű sorrendje. A választott nyelvi szabályok befolyásolhatják az ékezetes betűk helyét, és egyes beállításoknál az egyenlőség értelmezését is. A kolláció ezért a rendezés mellett az összehasonlításoknál is fontos.",
            "Átírás és indexelés", "A lower(name), a LIKE és az egyenlőség eltérő művelet. Attól, hogy egy mintában nincs helyettesítő karakter, még ellenőrizni kell a típus és a kolláció támogatott viselkedését. Egy index keresési sorrendjének is illeszkednie kell a lekérdezés összehasonlításához."),
        "plan" => Sections(
            "A tervfa olvasása", "A beolvasó műveletek sorokat szolgáltatnak a felettük álló szűrésnek, kapcsolásnak, rendezésnek vagy összesítésnek. A Seq Scan a táblát járja be; az Index Scan indexen keresztül keresi a megfelelő sorokat. Egy összetett lekérdezésben ezek több ágon is megjelenhetnek.",
            "Becslés és tényleges mérés", "A sima EXPLAIN a tervező várakozásait mutatja. Az EXPLAIN ANALYZE végre is hajtja a lekérdezést, ezért mért sor- és időadatokat ad. A becsült költség saját összehasonlítási egység, nem milliszekundum; a szülő és gyermek idők egyszerű összeadása pedig többször számolhatja ugyanazt a munkát."),
        "benchmark" => Sections(
            "Egyezés előbb, gyorsulás utána", "Egy gyorsabb lekérdezés nem megfelelő csere, ha más sorokat ad. Az összehasonlításban az ismétlődő sorok darabszáma is számít: két azonos sor nem ugyanaz, mint egy. A vizsgált adatokon kapott egyezés teszteredmény, nem bizonyítás minden elképzelhető jövőbeli adatra.",
            "Miért mérünk többször?", "A gyorsítótár, a párhuzamos terhelés és az adatbázis háttérmunkája módosíthatja az időt. Több mérési pár és a medián csökkenti egy kiugró futás hatását. Üres eredmény vagy nagyon rövid futás esetén különösen óvatosan értékeljük a százalékos eltérést: a nagy arány mögött is állhat csekély időnyereség."),
        "trigram-search" => Sections(
            "Keresés a szöveg belsejében", "A '%alma%' minta a vadalma szóban is találatot ad. Ilyenkor nem ismert a keresett szöveg kezdete, így a szokásos B-fa nem tud egyszerű kezdő tartományt kijelölni. A pg_trgm a szöveget karakterhármasok alapján vizsgálja, és megfelelő indexszel jelölteket kereshet.",
            "Mikor érdemes vizsgálni?", "A GIN vagy GiST trigramindex gyakori részszöveges keresésnél lehet hasznos. Rövid, kevés használható karakterhármast tartalmazó minta esetén a nyereség korlátozott lehet. Az index létrehozása külön adatbázis-módosítás; a program ezt javaslatként jelzi, nem végzi el automatikusan."),
        "foreign-key-index" => Sections(
            "Hivatkozás és keresés külön feladat", "Az orders.customer_id idegen kulcsa biztosíthatja, hogy a rendelés létező ügyfélhez tartozzon. Az ügyfelet azonosító kulcs mögött van egyediséget biztosító index, de a rendelések hivatkozó oszlopára nem készül automatikusan külön index.",
            "A meglévő indexek vizsgálata", "A customer_id keresését már segítheti egy alkalmas összetett index is. Új index előtt ezért a meglévő kulcsokat és a tényleges lekérdezéseket nézzük meg. Az index olvasásnál és hivatkozás-ellenőrzésnél segíthet, de helyet foglal és a rendelésmódosítások költségét is növelheti."),
        "CONCATENATION_IN_PREDICATE" or "CONCATENATION_WITH_HIGH_REMOVAL" => Sections(
            "Az összefűzés jelentése", "A first_name || ' ' || last_name = 'Anna Nagy' a teljes összeállított szöveget vizsgálja. Külön oszlopfeltételekre bontásnál a szóközök, a NULL-kezelés és az adatokban előforduló elválasztó is számít; a szöveg szétvágása nem általános, biztonságos átírás.",
            "A megfigyelés értékelése", "Ha a terv sok sort utólag szűr ki, érdemes megvizsgálni a megfelelő kifejezésindexet vagy a keresés felépítését. A kiszűrt sorok száma önmagában még nem bizonyít lassulást: a teljes időt, a beolvasás költségét és a tényleges keresési igényt együtt értékeljük."),
        "CASE_IN_PREDICATE" or "CASE_FILTER_WITH_HIGH_REMOVAL" => Sections(
            "Több keresési eset egy feltételben", "Egy CASE a paraméter alapján választhatja ki, hogy a névre vagy az azonosítóra szűrünk. A két eset eltérő indexet és eltérő mennyiségű találatot igényelhet, még ha ugyanaz a lekérdezésszöveg is fut.",
            "Külön esetek összehasonlítása", "Érdemes mindegyik fontos paraméterértékkel megnézni a tervet. A külön lekérdezésekre bontás egyszerűsítheti a keresést, de meg kell őriznie az ELSE ág és a NULL értékek viselkedését is. A jelzés vizsgálati irány; nem automatikus engedély az ágak elhagyására."),
        "RANDOM_ORDERING" or "RANDOM_ORDERING_WITH_SPILL" => Sections(
            "Kevés kimenethez is sok munka társulhat", "Az ORDER BY random() LIMIT 10 nem feltétlenül tíz sort olvas. A véletlen sorrend meghatározásához sok jelölt sorhoz kell értéket készíteni és kiválasztani a legelsőket. A LIMIT a végső eredményt korlátozza, nem feltétlenül a bemeneti munkát.",
            "Mintavétel és véletlen sorrend", "Más mintavételi módszer kevesebb adatot vizsgálhat, de nem biztos, hogy ugyanazt az eloszlást vagy pontos sorszámot adja. Először a feladat követelményét tisztázd. Ha a terv lemezhasználatot is mutat, a feldolgozott sorok száma és a rendezési memória együtt magyarázhatja a költséget."),
        _ => []
    };
    private static IReadOnlyList<KnowledgeSection> Sections(string title, string text, string secondTitle, string secondText) =>
        [new(title, text), new(secondTitle, secondText)];
}
