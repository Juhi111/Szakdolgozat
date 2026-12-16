using System.Text.Json;
using System.Text.Json.Serialization;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Models.History;

/// <summary>Menthető összehasonlítás; a méréseket nyers mintákból állítjuk helyre.</summary>
public sealed class HistoryComparison
{
    [JsonRequired]
    public AnalysisHistoryEntry Suggested { get; set; } = new();
    public AnalysisHistoryEntry? MeasuredOriginal { get; set; }
    [JsonRequired]
    public SqlRewriteSuggestion? Suggestion { get; set; }
    public QueryResultCheck? ResultCheck { get; set; }
    [JsonRequired]
    public List<BenchmarkSample> Samples { get; set; } = new();
    public DateTimeOffset? MeasuredAt { get; set; }
    public string? Method { get; set; }
    public RewriteMetadataCheck? MetadataCheck { get; set; }
    public string? MetadataDescription { get; set; }
    [JsonRequired]
    public List<HistoryStepMeasurement> Steps { get; set; } = new();
}

public sealed record HistoryStepMeasurement(int Index, string Title, string? BeforeSql, string? AfterSql,
    QueryResultCheck ResultCheck, IReadOnlyList<BenchmarkSample> Samples, string? OriginalPlanJson,
    string? SuggestedPlanJson, DateTimeOffset CapturedAt);

/// <summary>A terv külön tárolt szerkezete forrásfájlok nélkül is visszanézhető.</summary>
public sealed class HistoryPlanSnapshot
{
    public HistoryPlanNode Root { get; set; } = new();
    public double? JitTime { get; set; }
}

public sealed class HistoryPlanNode
{
    public string NodeType { get; set; } = string.Empty;
    public string? RelationName { get; set; }
    public double? PlanRows { get; set; }
    public double? ActualRows { get; set; }
    public double? StartupCost { get; set; }
    public double? TotalCost { get; set; }
    public double? ActualTotalTime { get; set; }
    public double? ActualLoops { get; set; }
    public Dictionary<string, JsonElement> AdditionalProperties { get; set; } = new();
    public List<string> FilterExpressionSignatures { get; set; } = new();
    public List<HistoryPlanNode> Children { get; set; } = new();
}
