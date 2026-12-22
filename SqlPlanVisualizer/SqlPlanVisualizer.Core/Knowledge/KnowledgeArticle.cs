namespace SqlPlanVisualizer.Core.Knowledge;

public sealed class KnowledgeArticle
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Category { get; init; } = "";
    public string Summary { get; init; } = "";
    public string Risk { get; init; } = "";
    public string[] Keywords { get; init; } = [];
    public string[] RuleIds { get; init; } = [];
    public KnowledgeTable[] Inputs { get; init; } = [];
    public KnowledgeExample[] Examples { get; init; } = [];
    public KnowledgeSection[] Sections { get; init; } = [];
    public KnowledgeSource[] Sources { get; init; } = [];
}
public sealed record KnowledgeSection(string Title, string Text);
public sealed record KnowledgeSource(string Title, string Url);
public sealed record KnowledgeMetric(string Label, double Value);
public sealed class KnowledgeRow
{
    public string[] Values { get; init; } = [];
    public bool Highlight
    {
        get; init;
    }
}
public sealed class KnowledgeTable
{
    public string Title { get; init; } = "";
    public string[] Columns { get; init; } = [];
    public KnowledgeRow[] Rows { get; init; } = [];
    public bool HasHighlightedRows => Rows.Any(row => row.Highlight);
}
public sealed class KnowledgeExample
{
    public string Title { get; init; } = "";
    public string Sql { get; init; } = "";
    public string Explanation { get; init; } = "";
    public string Change { get; init; } = "";
    public KnowledgeTable Result { get; init; } = new();
    public string Visual { get; init; } = "table";
    public bool IncludesWholeDay
    {
        get; init;
    }
    public double EstimatedRows
    {
        get; init;
    }
    public double ActualRows
    {
        get; init;
    }
    public string MetricTitle { get; init; } = "";
    public string MetricUnit { get; init; } = "";
    public KnowledgeMetric[] Metrics { get; init; } = [];
}
