using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public static class ForeignKeyIndexAnalysis
{
    public static IEnumerable<IndexObservation> Evaluate(DatabaseTableMetadata table, PlanNode root)
    {
        if (table.RelationKind != "r" || table.HasDescendants != false)
            yield break;
        foreach (var key in table.Keys.Where(k => k.Kind == "f" && k.Columns.Count > 0 && k.Columns.Distinct().Count() == k.Columns.Count))
        {
            bool Supports(DatabaseIndexMetadata index)
            {
                var prefix = index.Elements.Where(e => !e.Included).OrderBy(e => e.Position).Take(key.Columns.Count).ToArray();
                return index.IsUsable && index.Method == "btree" && index.Predicate is null && index.HasDefaultOperatorClasses &&
                    prefix.Length == key.Columns.Count && prefix.All(e => e.Column is not null) &&
                    prefix.Select(e => e.Column!).ToHashSet(StringComparer.Ordinal).SetEquals(key.Columns);
            }
            if (table.Indexes.Any(Supports))
                continue;
            bool repeated = Nodes(root).Any(n => n.NodeType == "Seq Scan" && n.RelationName == table.Table &&
                SqlPlanVisualizer.Core.Analysis.PlanNodePropertyReader.TryReadString(n, "Schema", out var schema) && schema == table.Schema &&
                n.ActualLoops is double loops && double.IsFinite(loops) && loops >= 100);
            string columns = string.Join(", ", key.Columns.Select(Quote));
            string ddl = $"CREATE INDEX ON {Quote(table.Schema)}.{Quote(table.Table)} ({columns});";
            yield return new IndexObservation("Általános adatbázis-javaslat: idegen kulcsot támogató index",
                "Ez a tábla szerkezetére vonatkozó javaslat; a mostani SQL gyorsulását ettől nem igazoltuk. " +
                $"A(z) {key.Name} idegen kulcs oszlopaihoz ({string.Join(", ", key.Columns)}) nem találtunk érvényes, teljes, alapértelmezett operátorosztályú B-tree indexet megfelelő kezdő kulcsokkal. " +
                (repeated ? "A terv ugyanennél a táblánál sokszor ismételt teljes bejárást is mutat. Azt nem igazoltuk, hogy ennek oka éppen ez az idegen kulcs. " : "Ez önmagában nem bizonyít teljesítményproblémát. ") +
                "A részleges, kifejezéses és más típusú indexek alkalmazhatóságát külön kell ellenőrizni. Gyakori kapcsolásnál és a hivatkozott sorok módosításánál lehet hasznos; kis táblán felesleges is lehet. " +
                "Ellenőrizendő DDL-minta (nem futtatjuk automatikusan): " + ddl + " Az új index tárhelyet és írási munkát igényel; létrehozás előtt egyeztesd az üzemeltetési módot.")
            {
                RuleId = "FOREIGN_KEY_INDEX_CANDIDATE",
                SuggestedSql = ddl,
                Assessment = new() { Evidence = [new(EvidenceSource.DatabaseMetadata, key.Details), new(EvidenceSource.DatabaseMetadata, "Támogató B-tree index nem azonosítható a vizsgált feltételekkel")] }
            };
        }
    }
    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    private static IEnumerable<PlanNode> Nodes(PlanNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var item in Nodes(child))
                yield return item;
    }
}
