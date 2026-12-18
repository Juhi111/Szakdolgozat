namespace SqlPlanVisualizer.Core.Models;

public enum EvidenceSource
{
    SqlSyntax, MeasuredPlan, EstimatedPlan, DatabaseMetadata
}
public enum EvidenceConfidence
{
    Observation, SupportedAssociation
}
/// <summary>Megfigyelés, nem ok-okozati bizonyítás. A hiányzó mérés null, nem nulla.</summary>
public sealed record FindingEvidence(EvidenceSource Source, string Detail, double? Value = null, string? Unit = null);
public sealed class FindingAssessment
{
    public FindingAssessment Snapshot() => new()
    {
        Confidence = Confidence, NodePath = NodePath, SourceOffset = SourceOffset,
        InclusiveTimePerLoopMs = InclusiveTimePerLoopMs, Evidence = Evidence.ToList()
    };

    public EvidenceConfidence Confidence { get; init; } = EvidenceConfidence.Observation;
    public string? NodePath
    {
        get; set;
    }
    public int? SourceOffset
    {
        get; init;
    }
    // Végrehajtásonkénti, a gyermekműveleteket is tartalmazó idő; nem önálló hozzájárulás a teljes futásidőhöz.
    public double? InclusiveTimePerLoopMs
    {
        get; init;
    }
    public List<FindingEvidence> Evidence { get; init; } = new();
}
