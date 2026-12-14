namespace SqlPlanVisualizer.Core.Knowledge;

/// <summary>Bevezető adatbázis-fogalmak hétköznapi példákkal, az optimalizálási szövegektől külön.</summary>
internal static class SqlDatabaseBasicsArticles
{
    // Szakmai háttér: PostgreSQL 16 dokumentáció, saját megfogalmazású példákkal.
    // tutorial-arch.html, tutorial-concepts.html, tutorial-select.html, ddl-basics.html,
    // ddl-schemas.html, ddl-constraints.html, tutorial-fk.html, dml.html,
    // dml-update.html, dml-delete.html, tutorial-transactions.html, tutorial-views.html,
    // rules-materializedviews.html: https://www.postgresql.org/docs/16/
    public static IReadOnlyList<SqlKnowledgeArticle> Articles { get; } = Array.AsReadOnly(new[]
    {
        Article("database-system", "Adatbázis, adatbázis-kezelő és PostgreSQL",
            "Az adatbázis összetartozó adatok rendezett tárolója. Az adatbázis-kezelő az a program, amely tárolja, lekérdezi és módosítja ezeket. A PostgreSQL ilyen adatbázis-kezelő; az SQL pedig a vele való kommunikáció egyik nyelve.",
            "Egy webáruház példája", "Az áruház ügyfelei, termékei és rendelései külön táblákban szerepelhetnek ugyanabban az adatbázisban. Az alkalmazás azt kéri a PostgreSQL-től, hogy keresse meg egy ügyfél rendeléseit. Az adatbázis-kezelő elvégzi a munkát, majd visszaküldi az eredményt. Egy PostgreSQL-kiszolgáló több külön adatbázist is kezelhet, például egyet az éles alkalmazáshoz és egyet a teszteléshez.",
            "Kiszolgáló és kliens", "A pgAdmin és ez az alkalmazás kliens: kéréseket küld a kiszolgálónak. A tényleges tárolás és SQL-végrehajtás a PostgreSQL oldalán történik, akár ugyanazon a gépen, akár egy másikon. Emiatt csatlakozáskor nemcsak a gépet és a portot, hanem a kívánt adatbázist és a felhasználót is megadjuk. A felhasználó jogosultságai határozzák meg, milyen adatokhoz és műveletekhez férhet hozzá."),

        Article("table-row-column", "Tábla, sor, oszlop és egyed",
            "Egy tábla hasonló egy jól felépített nyilvántartáshoz: az oszlopok a tulajdonságokat, a sorok az egyes bejegyzéseket adják. A sort rekordnak is nevezzük. Egyed az a dolog, amelyről adatot tartunk nyilván, például egy termék.",
            "Hogyan olvass egy táblát?", "A products táblában a product_id, name és price három oszlop lehet. A 42, 'Bögre', 2500 értékeket tartalmazó sor egy konkrét terméket ír le: azonosítója 42, neve Bögre, ára 2500. A name az egyed egyik tulajdonsága, más szóval attribútuma. Egy cella egy adott sor és oszlop találkozásánál található érték.",
            "A szerkezet és az adatok", "Az oszlopok neve és [adattípusa](concept:types) a tábla szerkezetéhez tartozik, a sorok száma pedig a felvitt adatokkal változik. Egy üres táblának is vannak oszlopai. Az adatbázis nem ígér állandó sorrendet a soroknak: ha név szerint szeretnéd látni a termékeket, ORDER BY name szükséges. A sorok biztos megkülönböztetésére [elsődleges kulcsot](concept:keys) használhatunk."),

        Article("sql-language", "SQL: mit kérünk az adatbázistól?",
            "Az SQL adatbázisok kezelésére szolgáló nyelv. Lekérdezésnél elsősorban azt írjuk le, milyen eredményt kérünk: honnan származzanak az adatok, milyen feltételnek feleljenek meg, és milyen oszlopokat lássunk.",
            "A kérés és a megvalósítás", "A SELECT name FROM products WHERE price < 3000 az olcsóbb termékek nevét kéri. Nem írjuk elő, hogy a program egyesével olvassa végig a táblát vagy indexben keressen. Erről a PostgreSQL a [végrehajtási terv](concept:plan) készítésekor dönt. Ezért két különböző SQL-szöveg is vezethet azonos tervhez, és ugyanaz az SQL más adatok mellett más tervet kaphat.",
            "Többféle feladat, többféle utasítás", "A [SELECT](concept:select) lekérdez, az INSERT új sorokat ad hozzá, az UPDATE meglévő adatokat módosít, a DELETE sorokat töröl. A CREATE TABLE és az ALTER TABLE a táblák szerkezetét hozza létre vagy alakítja át. Az utóbbi csoportot adatdefiníciós nyelvnek, röviden DDL-nek is nevezik. A példákban használt angol szavak SQL-kulcsszavak; az alkalmazás ezeket az utasításokat küldi az adatbázisnak."),

        Article("schema", "Séma és a táblák teljes neve",
            "A séma az adatbázison belüli névtér: segít csoportokba rendezni a táblákat, nézeteket és rutinokat. A szakdoga_lab.orders névben a szakdoga_lab a séma, az orders a tábla neve.",
            "Miért hasznos a séma?", "Egy adatbázisban létezhet sales.orders és archive.orders is. A két tábla rövid neve azonos, de más sémához tartoznak, ezért külön objektumok. Hasonló ez a külön mappákban tárolt, azonos nevű fájlokhoz, bár a PostgreSQL-sémák nem ágyazhatók egymásba. A séma nem külön adatbázis: egy lekérdezés megfelelő jogosultsággal több séma tábláit is összekapcsolhatja.",
            "Mi történik rövid névnél?", "A FROM orders esetében a PostgreSQL a search_path beállítás sorrendjében keresi a megfelelő táblát. Ezért két kapcsolatban ugyanaz a rövid név eltérő táblát is jelenthet. A FROM szakdoga_lab.orders egyértelműen megnevezi a sémát is. Rutinok és tesztpéldák olvasásakor ez segít megérteni, pontosan melyik adathalmazon dolgozik a lekérdezés."),

        Article("relationships", "Táblák kapcsolata és idegen kulcs",
            "A kapcsolódó adatokat gyakran külön táblákban tartjuk. A customers az ügyfeleket, az orders a rendeléseket tárolhatja. Az orders.customer_id azt jelzi, melyik ügyfélhez tartozik egy rendelés.",
            "Egy ügyfél, több rendelés", "A customers táblában a customer_id [elsődleges kulcs](concept:keys): egy ügyfelet azonosít. Az orders.customer_id idegen kulcsa erre hivatkozhat. Így a 42-es ügyfélazonosítóval rögzített rendeléshez léteznie kell a megfelelő ügyfélnek. Több rendelés is hivatkozhat ugyanarra az ügyfélre; ez egy-a-többhöz kapcsolat. Ha minden rendeléshez kötelező ügyfél, a hivatkozó oszlopon NOT NULL is szükséges.",
            "Hivatkozás és összekapcsolás", "Az idegen kulcs az adatok összhangját ellenőrző szabály. A [JOIN](concept:join) ettől külön művelet: lekérdezéskor egymás mellé teszi az összetartozó sorokat. JOIN idegen kulcs nélkül is írható. Több-a-többhöz kapcsolatnál köztes tábla segíthet: a rendelés tételei megadják, melyik rendelés melyik terméket és milyen mennyiségben tartalmazza. A hivatkozott sor törlésekor követendő viselkedést az idegen kulcs beállítása szabályozza."),

        Article("constraints", "Megszorítások és alapértelmezett értékek",
            "A megszorítás olyan adatbázis-szabály, amely megakadályoz bizonyos hibás adatok tárolását. Nem elég, hogy egy ár szám legyen: például azt is előírhatjuk, hogy ne lehessen negatív.",
            "Milyen szabályt válassz?", "A NOT NULL megköveteli az érték jelenlétét, a UNIQUE egyediséget ír elő, a CHECK feltételt vizsgál. Egy termék price numeric NOT NULL CHECK (price >= 0) oszlopa például nem fogad el hiányzó vagy negatív árat. Az [elsődleges kulcs](concept:keys) a sort azonosítja, az [idegen kulcs](concept:relationships) pedig egy másik sorra való hivatkozást ellenőriz. Ezek a szabályok az alkalmazásból és a közvetlenül küldött SQL-ből érkező adatokra is vonatkoznak.",
            "Mit jelent a DEFAULT?", "A DEFAULT kiinduló értéket ad, ha beszúráskor nem adunk meg másikat: a quantity integer DEFAULT 1 például egy darabot feltételez. Ettől még külön szabály kellhet a negatív vagy [NULL](concept:null) mennyiség tiltására. A CHECK (quantity > 0) önmagában nem tiltja a NULL-t, mert az ismeretlen eredményt elfogadja; a kötelező értékhez NOT NULL is kell."),

        Article("data-changes", "Adatok felvétele, módosítása és törlése",
            "Az adatok kezelésének négy alapműveletét gyakran CRUD néven emlegetik: létrehozás, olvasás, módosítás és törlés. Táblasoroknál ezek SQL-párja az INSERT, SELECT, UPDATE és DELETE.",
            "Egy termék életútja", "Az INSERT INTO products (product_id, name, price) VALUES (42, 'Bögre', 2500) új terméket rögzít. A SELECT name, price FROM products WHERE product_id = 42 lekérdezi. Az UPDATE products SET price = 2700 WHERE product_id = 42 megváltoztatja az árát. A DELETE FROM products WHERE product_id = 42 eltávolítja a sort; a tábla és annak oszlopai ettől még megmaradnak.",
            "Mely sorokat érinti?", "Az UPDATE és DELETE WHERE feltétele határozza meg az érintett sorokat. Feltétel nélkül az összes sorra vonatkoznak. A SET csak a felsorolt oszlopok új értékét adja meg, a sor többi adata változatlan marad. Ugyanazzal a WHERE feltétellel írt SELECT segíthet előre áttekinteni a kijelölt sorokat. Több összetartozó módosítást [tranzakcióba](concept:transaction) rendezhetünk."),

        Article("transaction", "Tranzakció, COMMIT és ROLLBACK",
            "A tranzakció összetartozó adatbázis-műveleteket fog össze. A cél, hogy a módosítások együtt váljanak véglegessé, vagy együtt legyenek visszavonhatók, ha a feladat nem fejezhető be.",
            "Egy rendelés több lépése", "Rendeléskor létrejöhet egy új orders sor, több rendelési tétel, és csökkenhet a raktárkészlet. Ha csak a lépések egy része sikerül, az adatok ellentmondhatnak egymásnak. A BEGIN indítja a tranzakciót, a COMMIT véglegesíti a sikeres módosításokat, a ROLLBACK pedig visszavonja a még le nem zárt tranzakció változtatásait. A már COMMIT-tal lezárt műveleteket egy későbbi ROLLBACK nem vonja vissza.",
            "Mit látnak a többiek?", "Más kapcsolatok nem látják a folyamatban lévő tranzakció be nem fejezett módosításait. Az, hogy egy hosszabb tranzakció olvasásai pontosan mely közben véglegesített változásokat látják, az izolációs szinttől is függ. A tranzakció így nem pusztán a visszavonás eszköze: az együtt dolgozó alkalmazások számára is rendezett adatkezelést ad. PostgreSQL-ben egy önálló utasítás is tranzakcióban fut."),

        Article("view", "Nézet és materializált nézet",
            "A nézet, angolul view, névvel ellátott lekérdezés. Úgy kérdezhetünk belőle, mint egy táblából, miközben a háttérben az eredeti táblákból állítja elő az adatokat.",
            "Egy gyakran használt lista", "A CREATE VIEW active_products AS SELECT product_id, name, price FROM products WHERE active = true elnevezi az aktív termékek lekérdezését. Ezután a SELECT * FROM active_products ugyanennek a listának a lekérését jelenti. A hagyományos nézet a lekérdezés definícióját tárolja, nem annak külön eredménymásolatát. Segít elrejteni egy bonyolult lekérdezés részleteit, de önmagában nem garantál gyorsabb futást.",
            "Mikor tároljuk az eredményt is?", "A materializált nézet a kiszámított sorokat is eltárolja. Például egy napi értékesítési összesítés így gyorsan olvasható, de a forrástáblák változásai nem jelennek meg benne automatikusan. Újraszámításához REFRESH MATERIALIZED VIEW szükséges. A választásnál ezért az olvasási sebesség mellett a frissesség és a frissítés költsége is számít. Egy gyors, de tegnapi összesítés más feladatra való, mint a pillanatnyi rendeléslista.")
    });

    private static SqlKnowledgeArticle Article(string id, string title, string explanation,
        string firstTitle, string firstText, string secondTitle, string secondText) =>
        new(id, title, SqlKnowledgeCatalog.Basics, explanation, "")
        {
            Sections = Array.AsReadOnly(new[] { new KnowledgeSection(firstTitle, firstText), new KnowledgeSection(secondTitle, secondText) })
        };
}
