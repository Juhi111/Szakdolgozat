using System.Text.Json;

namespace SqlPlanVisualizer.Core.Models
{
    /// <summary>Egy EXPLAIN-művelet adatai és gyermekei; a hiányzó mérési érték null marad.</summary>
    public class PlanNode
    {
        /// <summary>Előbb ezt a csomópontot, majd sorrendben a gyermekei teljes részfáit járja be.</summary>
        public IEnumerable<PlanNode> DescendantsAndSelf()
        {
            yield return this;
            foreach (var child in Children)
                foreach (var node in child.DescendantsAndSelf())
                    yield return node;
        }
        public string NodeType { get; set; } = string.Empty;
        public string? RelationName { get; set; }
        public List<PlanNode> Children { get; set; } = new();
        // A becsült és tényleges sorszám csomópontonként értendő; a tényleges érték ciklusonkénti átlag.
        public double? PlanRows { get; set; }
        public double? ActualRows { get; set; }
        // A költség a tervező becslési egysége, nem ezredmásodperc.
        public double? StartupCost { get; set; }
        public double? TotalCost { get; set; }
        // EXPLAIN-idő ezredmásodpercben, ciklusonként; a gyermek munkáját is tartalmazhatja.
        public double? ActualTotalTime { get; set; }
        public double? ActualLoops { get; set; }
        /// <summary>A Filter támogatott részkifejezéseinek AST-azonosítói.</summary>
        public HashSet<string> FilterExpressionSignatures { get; } = new(StringComparer.Ordinal);
        // A külön tulajdonság nélküli JSON-mezők (például Sort Method vagy Buffers) is megmaradnak.
        public Dictionary<string, JsonElement> AdditionalProperties { get; } = new();
    }
}
