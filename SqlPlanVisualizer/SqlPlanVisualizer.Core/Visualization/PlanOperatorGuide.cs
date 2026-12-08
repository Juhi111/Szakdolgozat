namespace SqlPlanVisualizer.Core.Visualization;

public static class PlanOperatorGuide
{
    public static string Describe(string type) => type switch
    {
        "Seq Scan" => "Sorban átolvassa a táblát. Nagy táblán, kevés találat keresésekor sok felesleges sort is megvizsgálhat. Kis táblán vagy sok találatnál viszont jó választás lehet.",
        "Index Scan" => "Index segítségével keresi meg a sorokat, majd a táblából olvassa ki a szükséges adatokat.",
        "Index Only Scan" => "Az indexből is kiolvashatja a kért adatokat. A láthatóság ellenőrzéséhez időnként a táblát is fel kell keresnie.",
        "Bitmap Index Scan" => "Az index alapján összegyűjti a lehetséges találatok helyét; a kapcsolódó Bitmap Heap Scan olvassa be a táblát.",
        "Bitmap Heap Scan" => "Az indexszel megkeresett találatokhoz tartozó adatlapokat olvassa be, helyük szerinti sorrendben. Így nagy táblán, kevés érintett adatlapnál sok felesleges olvasást kerülhet el.",
        "Hash" => "Az egyik bemenet soraiból hash táblát készít a kapcsoláshoz.",
        "Hash Join" => "Hash táblában keresi az egyező kapcsolókulcsokat. A csomópont Join Type mezője mutatja a kapcsolás pontos változatát.",
        "Nested Loop" => "A külső bemenet soraihoz ismételten meghívja a belső oldalt. Kevés külső sor és hatékony belső keresés mellett jó választás lehet.",
        "Merge Join" => "A kapcsolókulcs szerint rendezett bemeneteket együtt haladva kapcsolja össze.",
        "Sort" => "A rendezési kulcs szerint rendezi a sorokat. A módszer és a memória- vagy lemezhasználat a részletes tervadatokban látható.",
        "Incremental Sort" => "A már részben rendezett bemenetet kisebb csoportokban rendezi tovább.",
        "Aggregate" => "Összesített értékeket számít. A Strategy és Group Key mezők mutatják a csoportosítás módját.",
        "Limit" => "Csak a kért számú sort továbbítja. Emiatt az alatta lévő műveletek a teljes bemenet feldolgozása előtt leállhatnak.",
        "Unique" => "Eltávolítja az ismétlődő sorokat a rendezett bemenetből.",
        "Gather" or "Gather Merge" => "Összegyűjti a párhuzamos feldolgozás sorait. A Gather Merge a bemenetek rendezését is megőrzi.",
        "Materialize" => "Megőrzi a bemenet sorait, hogy ismételt olvasáskor ne kelljen újra előállítani őket.",
        "Memoize" => "Eltárolja a korábbi paraméterértékekhez tartozó eredményeket, így ismételt kereséskor felhasználhatja őket.",
        "Append" or "Merge Append" => "Több bemenet eredményét egyesíti. A Merge Append rendezett bemenetekből rendezett eredményt ad.",
        "WindowAgg" => "A sorok megtartása mellett ablakfüggvényeket számít, például sorszámot vagy csoporton belüli összeget.",
        "CTE Scan" or "Subquery Scan" => "Egy köztes lekérdezési eredmény sorait olvassa és szükség esetén szűri.",
        "Result" => "Kifejezéseket értékel ki, vagy egyszer ellenőrizhető feltételt vizsgál.",
        _ => "Ehhez a művelethez még nincs külön oktató magyarázat. Az alábbi tervadatok és a kapcsolódó találatok segítenek az értelmezésében."
    };
}
