using System.Text.Json.Serialization;

namespace SqlPlanVisualizer.Core.Models.History;

/// <summary>Egy párosított elemzés menthető pillanatképe.</summary>
public class AnalysisHistoryEntry
{
    public string? Label { get; set; }
    public bool IsSqlOnly { get; set; }
    public bool IsPlanOnly { get; set; }
    public HistoryPlanSnapshot? Plan { get; set; }
    public HistoryComparison? Comparison { get; set; }

    public bool IsOffline { get; set; }
    [JsonRequired]
    public int FormatVersion { get; set; } = 1;

    [JsonRequired]
    public Guid Id { get; set; } = Guid.NewGuid();

    [JsonRequired]
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    public int StatementIndex { get; set; }

    public int PlanIndex { get; set; }

    public double? PlanningTime { get; set; }

    public double? ExecutionTime { get; set; }

    public PlanOrigin? PlanOrigin { get; set; }

    public SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot? IndexAssessment { get; set; }

    public string? SqlText { get; set; }

    public string? ExplainJson { get; set; }

    [JsonRequired]
    public List<HistoryFinding> SqlFindings { get; set; } = new();

    [JsonRequired]
    public List<HistoryFinding> PlanFindings { get; set; } = new();

    [JsonRequired]
    public List<HistoryFinding> CombinedFindings { get; set; } = new();
}
