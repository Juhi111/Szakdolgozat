using System.Globalization;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Visualization;

public static class PlanNodeNarrative
{
    private static string N(double n) => n.ToString("N3", CultureInfo.GetCultureInfo("hu-HU"));
    public static string Describe(PlanNode node)
    {
        string text = PlanOperatorGuide.Describe(node.NodeType);
        if (node.ActualLoops == 0)
            return text + " Ebben a mérésben ez a művelet nem futott le; nulla ismétlés szerepel a tervben.";
        if (node.ActualRows is double rows && double.IsFinite(rows) && rows >= 0)
            text += $" Ebben a tervben végrehajtásonként átlagosan {N(rows)} sort adott tovább.";
        else
            text += " Mért sorszám nincs; a becslésből nem állapítható meg a ténylegesen elvégzett munka.";
        if (node.ActualLoops is double loops && double.IsFinite(loops) && loops > 0)
            text += $" Végrehajtások száma: {N(loops)}.";
        if (node.ActualTotalTime is double time && double.IsFinite(time) && time >= 0)
            text += $" Az átlagos idő {N(time)} ms végrehajtásonként, a gyermekműveletekkel együtt. Ez nem kizárólag ennek a műveletnek az ideje.";
        foreach (string key in new[] { "Rows Removed by Filter", "Rows Removed by Join Filter", "Rows Removed by Index Recheck" })
            if (node.AdditionalProperties.TryGetValue(key, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Number && value.TryGetDouble(out double removed) && double.IsFinite(removed) && removed >= 0)
                text += $" {key}: átlagosan {N(removed)} kiszűrt sor végrehajtásonként.";
        text += " A kapcsolódó találatoknál látható, hogy a jelenlegi szabályok milyen vizsgálatot javasolnak.";
        return text;
    }
}
