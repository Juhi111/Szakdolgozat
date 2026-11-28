# Eredményablak és vizuális összehasonlítás

A főablak a bemenetek és a futtatás helye. Az elemzés után megnyíló eredményablak két füle: **Összegzés** és **Végrehajtási terv**. Nincs második tervmegjelenítő a főablakban, és nincs külön Interaktív terv gomb.

Fájlos elemzés után a kiválasztott SQL/terv párosítását jóvá kell hagyni, mert a fájlok eredete nem igazolja az összetartozást; ezután ugyanaz az eredményablak nyílik meg, mint adatbázisos elemzésnél. Ha hiányzik valamelyik bemenet, a főablak jelzi a következő lépést.

## Terv megértése

A grafikus fa a tényleges EXPLAIN-kapcsolatokat mutatja. A nyilak a gyermekből a szülő felé továbbított sorokat jelölik, nem időbeli végrehajtási sorrendet. A kártyák kijelölhetők, a fa nagyítható és görgethető, az ágak összecsukhatók. Ezek nem indítanak adatbázis-lekérdezést.

A kijelölt művelet magyarázata kiegészül a konkrét sor-, ismétlés-, idő- és eldobási adatokkal. A részleteknél láthatók a tervtalálatok és az elemzés által azonosított SQL-kapcsolatok. Hiányzó adat nem nulla. Nulla ismétlésnél jelezzük, hogy a művelet nem futott le.

Az idő per végrehajtás átlag, a gyermekeket is tartalmazza. Nem számítunk kizárólagos időt vagy szülő–gyerek összeadást. A pontos SQL-részlet automatikus kiemelése, a képexport és az egérrel húzható vászon még nem része a nézetnek.

## Összehasonlítás

Az eredeti és javasolt grafikus terv egymás mellett látható. A lila keret az eltérő darabszámú művelet/tábla/index csoportokat jelöli; ez nem egyedi csomópontok párosítása. A szöveges értékelés elmagyarázza a megjelent, eltűnt vagy megváltozott darabszámú műveletek szerepét.

Ismételt mérés után közös skálán jelenik meg az eredeti és a javasolt medián; pontok mutatják az egyes futásokat. A skála a két adatsor közös maximuma. A költségből nem képzünk futásidőábrát.

Az átírási rangsor a külön mért lépéseket sorolja a mediánkülönbség szerint. A sávok közös skálán mutatják az abszolút eltérést; a türkiz csökkenés, a narancs növekedés. A legnagyobb csökkenés kiemeléséhez egyező, nem üres eredmény is szükséges. A kinyitható sorban megtekinthető az SQL, az ellenőrzés és a mérés. A külön mért lépések idejét nem adjuk össze.

A műveletszintű megfigyelés csak egyedi, azonos feltételű és szerkezetű részfákat vet össze. Nem állít okozati kapcsolatot, nem használja a fa pozícióját azonosságként, párhuzamos tervnél nem számít időnyereség-rangsort. Ha nincs megbízható pár, ezt kiírja.

## PDF

A mentési ablak fájltípus mezőjében **Rövid elemzési riport** az alapértelmezés. A **Részletes technikai riport** tartalmazza a teljes bizonyítékokat, metaadatokat és futási mintákat. A rövid riportban a fő megállapítások, a javasolt SQL, eredményellenőrzés, medián futásidőábra és a megmaradt javaslatok szerepelnek. Hossza a találatok és az SQL hosszától függ.

## Kézi próba

Windows alatt elemezd a `examples/evidence-rules/03-correlated-subquery` SQL/JSON párt. Erősítsd meg a fájlok párosítását, majd válts a Végrehajtási terv fülre. Válaszd az Aggregate, majd az events Seq Scan műveletet. Próbáld ki az összecsukást, nagyítást és egy ANALYZE-adatok nélküli tervet. Adatbázisos átírásnál indíts ismételt és lépésenkénti mérést, majd exportálj rövid és részletes PDF-et is.

### Műveletenkénti összehasonlító kártyák

A teljes futásidő értékelése egyszer jelenik meg, százalékos futásidő-csökkenéssel vagy növekedéssel. Alatta a műveletcsoportok eredeti és javasolt csomópontjai külön sávot kapnak, tervpozícióval, átlagos idővel, végrehajtásszámmal és sorszámmal. Az elhagyott és új csoportok elöl szerepelnek. Minden sáv közös skálán mutatja az egy végrehajtásra jutó, gyermekeket is tartalmazó időt. Hiányzó időadat nem nulla; nem készül kitalált pár az eltűnt csomópontnak. A sávok nem összegezhetők és nem bizonyítanak okozati időnyereséget. A külön átírásmérés továbbra is a teljes lekérdezés változását méri lépésenként.

Az azonos részfák technikai összehasonlítása a „Mérési körülmények és futtatások” alá került. Kézi ellenőrzéshez próbálj rendezést eltávolító, több azonos műveletet tartalmazó, illetve csak becsült tervet is.
