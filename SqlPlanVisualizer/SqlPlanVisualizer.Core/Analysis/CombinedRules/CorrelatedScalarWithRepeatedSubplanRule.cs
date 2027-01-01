using System.Text.Json;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Analysis.CombinedRules;

public sealed class CorrelatedScalarWithRepeatedSubplanRule : ICombinedAnalysisRule
{
    /// <summary>A SELECT-kimenet azonos pozíciójában szereplő SubPlan-névvel kapcsolja össze az alkérdést és az ismételt munkát.</summary>
    public IEnumerable<CombinedAnalysisFinding> Analyze(CombinedAnalysisResult analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        var root = analysis.Pair.Plan.Root;
        if (!root.AdditionalProperties.TryGetValue("Output", out var output) || output.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var occurrence in analysis.Pair.Statement.CorrelatedScalarOccurrences)
        {
            if (output.GetArrayLength() != occurrence.TargetCount || occurrence.TargetIndex >= output.GetArrayLength())
                continue;
            var expression = output[occurrence.TargetIndex];
            if (expression.ValueKind != JsonValueKind.String)
                continue;
            var matches = analysis.PlanFindings.Where(f => f.RuleId == "REPEATED_SUBPLAN" &&
                PlanNodePropertyReader.TryReadString(f.Node, "Subplan Name", out var name) &&
                expression.GetString() == $"({name})").ToArray();
            if (matches.Length != 1)
                continue;
            var finding = matches[0];
            yield return new CombinedAnalysisFinding
            {
                RuleId = "CORRELATED_SCALAR_WITH_REPEATED_SUBPLAN",
                RelatedSqlRuleId = "CORRELATED_SCALAR_SUBQUERY",
                Title = "A kimeneti alkérdés ismételt munkája a tervben is látszik",
                SqlObservation = $"A SELECT lista {occurrence.TargetIndex + 1}. eleme a külső sorra hivatkozó skalár alkérdés.",
                PlanObservation = finding.Description,
                Description = "A VERBOSE terv azonos kimeneti pozíciója név szerint erre a SubPlan műveletre hivatkozik. Ez az összerendelés nem bizonyítja, hogy egy JOIN gyorsabb lenne.",
                Recommendation = finding.Recommendation,
                RelatedPlanFinding = finding,
                Assessment = new()
                {
                    Confidence = EvidenceConfidence.SupportedAssociation,
                    SourceOffset = occurrence.SourceOffset,
                    NodePath = finding.Assessment?.NodePath,
                    Evidence = [new(EvidenceSource.SqlSyntax, "Kimeneti pozíció", occurrence.TargetIndex + 1), new(EvidenceSource.MeasuredPlan, expression.GetString()!)]
                }
            };
        }
    }
}
