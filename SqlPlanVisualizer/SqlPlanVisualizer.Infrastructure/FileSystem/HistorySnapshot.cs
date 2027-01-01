using System.Text.Json;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Infrastructure.FileSystem;

public sealed record RestoredHistorySnapshot(CombinedAnalysisResult Analysis, SqlRewriteComparison? Comparison,
    string? SqlText, bool IsSqlOnly, bool IsPlanOnly, CombinedAnalysisResult? SuggestedAnalysis);

/// <summary>Az előzmény visszaállítása kizárólag a mentett adatokat használja; nem elemez és nem futtat újra SQL-t.</summary>
public static class HistorySnapshot
{
    /// <summary>A megjelenített elemzésről leválasztott előzménymásolatot készít, opcionálisan az SQL- és tervforrások nélkül.</summary>
    public static AnalysisHistoryEntry Capture(CombinedAnalysisResult result, string? sql, bool includeSources,
        SqlRewriteComparison? comparison = null, string? label = null, CombinedAnalysisResult? suggestedResult = null, bool isSqlOnly = false)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (comparison is not null && !ReferenceEquals(comparison.Original, result))
            throw new ArgumentException("Az összehasonlítás másik eredeti elemzéshez tartozik.", nameof(comparison));
        if (suggestedResult is not null && (comparison is null || !ReferenceEquals(suggestedResult.Pair.Plan, comparison.SuggestedPlan)))
            throw new ArgumentException("A javasolt elemzés nem az összehasonlítás tervéhez tartozik.", nameof(suggestedResult));

        var entry = CaptureAnalysis(result, sql, isSqlOnly);
        entry.Label = label;
        if (comparison is not null)
        {
            var after = suggestedResult ?? new CombinedAnalysisResult(new(comparison.SuggestedStatement, comparison.SuggestedPlan), comparison.SqlFindings, comparison.PlanFindings);
            var saved = new HistoryComparison
            {
                Suggested = CaptureAnalysis(after, comparison.Suggestion.SuggestedSql, false),
                Suggestion = CopySuggestion(comparison.Suggestion, true),
                MetadataCheck = comparison.MetadataCheck,
                MetadataDescription = comparison.MetadataCheck.Description,
                Steps = comparison.StepMeasurements.Select(s => new HistoryStepMeasurement(s.Index, s.Title, s.BeforeSql, s.AfterSql,
                    s.Execution.ResultCheck, s.Execution.Benchmark.Samples.ToArray(), s.Execution.OriginalPlanJson,
                    s.Execution.SuggestedPlanJson, s.Execution.CapturedAt)).ToList()
            };
            if (comparison.MeasuredOriginalPlan is { } measured)
            {
                var measuredResult = new CombinedAnalysisResult(new(result.Pair.Statement, measured), result.SqlFindings, comparison.ComparisonOriginalFindings);
                if (result.IndexAssessment is { } assessment) measuredResult.SetIndexAssessment(assessment);
                saved.MeasuredOriginal = CaptureAnalysis(measuredResult, comparison.Suggestion.OriginalSql, false);
            }
            if (comparison.Execution is { } execution)
            {
                saved.ResultCheck = execution.ResultCheck;
                saved.Samples = execution.Benchmark.Samples.ToList();
                saved.MeasuredAt = execution.CapturedAt;
                saved.Method = execution.Benchmark.Method;
            }
            entry.Comparison = saved;
        }
        if (!includeSources) RemoveSources(entry);
        return entry;
    }

    /// <summary>Az elemzés megfigyeléseit és a teljes tervfa menthető másolatát állítja elő.</summary>
    private static AnalysisHistoryEntry CaptureAnalysis(CombinedAnalysisResult result, string? sql, bool isSqlOnly)
    {
        var entry = new AnalysisHistoryMapper().Map(result, true, sql, isSqlOnly ? null : ToExplainJson(result.Pair.Plan));
        entry.IsSqlOnly = isSqlOnly;
        entry.IsPlanOnly = result.Pair.Statement.StatementIndex == 0;
        entry.Plan = isSqlOnly ? null : new() { Root = CaptureNode(result.Pair.Plan.Root), JitTime = result.Pair.Plan.JitTime };
        return entry;
    }

    /// <summary>Mentett adatokból építi vissza az offline elemzést és összehasonlítást; sem új mérés, sem adatbázis-kérés nem történik.</summary>
    public static RestoredHistorySnapshot Restore(AnalysisHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var original = RestoreAnalysis(entry);
        SqlRewriteComparison? comparison = null;
        CombinedAnalysisResult? suggested = null;
        if (entry.Comparison is { Suggestion: { } suggestion } saved)
        {
            suggested = RestoreAnalysis(saved.Suggested);
            var measured = saved.MeasuredOriginal is null ? null : RestoreAnalysis(saved.MeasuredOriginal);
            comparison = new(original, CopySuggestion(suggestion, true), suggested.Pair.Plan, suggested.SqlFindings, suggested.PlanFindings, suggested.Pair.Statement)
            {
                MeasuredOriginalPlan = measured?.Pair.Plan,
                MeasuredOriginalFindings = measured?.PlanFindings,
                MetadataCheck = saved.MetadataCheck ?? RewriteMetadataCheck.NotChecked(saved.MetadataDescription ?? "Az eredeti metaadat-ellenőrzés nem került az előzménybe."),
                Execution = saved.ResultCheck is null ? null : new(saved.ResultCheck, new QueryBenchmark(saved.Samples),
                    saved.MeasuredOriginal?.ExplainJson ?? entry.ExplainJson ?? "", saved.Suggested.ExplainJson ?? "", saved.MeasuredAt ?? entry.CreatedAt),
                StepMeasurements = saved.Steps.Select(s => new RewriteStepMeasurement(s.Index, s.Title, s.BeforeSql ?? "", s.AfterSql ?? "",
                    new(s.ResultCheck, new QueryBenchmark(s.Samples), s.OriginalPlanJson ?? "", s.SuggestedPlanJson ?? "", s.CapturedAt))).ToArray()
            };
        }
        return new(original, comparison, entry.SqlText, entry.IsSqlOnly, entry.IsPlanOnly, suggested);
    }

    /// <summary>A tervfa visszaépítése után útvonal szerint az új csomópontokhoz kapcsolja a mentett megfigyeléseket.</summary>
    private static CombinedAnalysisResult RestoreAnalysis(AnalysisHistoryEntry entry)
    {
        PlanNode root;
        double? jit = entry.Plan?.JitTime;
        if (entry.Plan is { } savedPlan) root = RestoreNode(savedPlan.Root);
        else if (!entry.IsSqlOnly && !string.IsNullOrWhiteSpace(entry.ExplainJson))
        {
            var plans = new PostgreSqlPlanService().ParsePlans(entry.ExplainJson);
            var saved = plans.FirstOrDefault(p => p.PlanIndex == entry.PlanIndex) ?? plans[0];
            root = saved.Root;
            jit = saved.JitTime;
        }
        else root = new() { NodeType = entry.IsSqlOnly ? "SQL-elemzés (terv nélkül)" : "A terv nem került az előzménybe" };
        var plan = new ExecutionPlan(Math.Max(1, entry.PlanIndex), root)
        {
            Origin = entry.PlanOrigin,
            PlanningTime = entry.PlanningTime,
            ExecutionTime = entry.ExecutionTime,
            JitTime = jit
        };
        var paths = PlanTraversal.WithPaths(root, node => node.Children).ToDictionary(item => item.Path, item => item.Node);
        PlanNode FindNode(HistoryFinding finding) => finding.NodePath is { } path && paths.TryGetValue(path, out var node) ? node
            : new() { NodeType = finding.NodeType ?? "Nem mentett művelet", RelationName = finding.RelationName };
        var sqlFindings = entry.SqlFindings.Select(f => new SqlAnalysisFinding
        {
            StatementIndex = entry.StatementIndex,
            SourceOffset = f.SourceOffset,
            RuleId = f.RuleId,
            Title = f.Title,
            Description = f.Description,
            Recommendation = f.Recommendation,
            Assessment = f.Assessment
        }).ToArray();
        var plansByKey = new Dictionary<string, PlanAnalysisFinding>();
        var planFindings = entry.PlanFindings.Select(f =>
        {
            var finding = new PlanAnalysisFinding(FindNode(f))
            {
                PlanIndex = plan.PlanIndex,
                RuleId = f.RuleId,
                Title = f.Title,
                Description = f.Description,
                Recommendation = f.Recommendation,
                Assessment = f.Assessment
            };
            if (f.EvidenceKey is { } key) plansByKey.TryAdd(key, finding);
            return finding;
        }).ToArray();
        var statement = new SqlStatementSummary { StatementIndex = entry.StatementIndex, StatementType = entry.IsPlanOnly ? "Nincs SQL" : "Mentett SQL", TextLength = entry.SqlText?.Length ?? 0 };
        var result = new CombinedAnalysisResult(new(statement, plan), sqlFindings, planFindings) { IsOffline = true };
        if (entry.IndexAssessment is { } assessment) result.SetIndexAssessment(assessment);
        foreach (var f in entry.CombinedFindings)
        {
            var related = f.RelatedPlanKey is { } key && plansByKey.TryGetValue(key, out var matching) ? matching
                : new PlanAnalysisFinding(FindNode(f)) { PlanIndex = plan.PlanIndex, RuleId = f.RuleId, Title = f.Title };
            result.CombinedFindings.Add(new()
            {
                RuleId = f.RuleId,
                Title = f.Title,
                Description = f.Description,
                Recommendation = f.Recommendation,
                SqlObservation = f.SqlObservation ?? "",
                PlanObservation = f.PlanObservation ?? "",
                RelatedSqlRuleId = f.RelatedSqlRuleId,
                RelatedPlanFinding = related,
                Assessment = f.Assessment
            });
        }
        return result;
    }

    /// <summary>A forrásmezőket a már leválasztott pillanatképből törli, a mért számokat és találatokat megtartja.</summary>
    public static void RemoveSources(AnalysisHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.SqlText = null;
        entry.ExplainJson = null;
        if (entry.PlanOrigin is { } origin) entry.PlanOrigin = origin with { SqlText = null };
        if (entry.Plan is { } plan) RemoveNodeSources(plan.Root);
        if (entry.IndexAssessment is { } assessment)
            entry.IndexAssessment = new(assessment.CapturedAt, assessment.Source,
                assessment.Items.Select(i => i with { SuggestedSql = null }).ToArray(), assessment.Notices, assessment.Evidence);
        if (entry.Comparison is not { } comparison) return;
        RemoveSources(comparison.Suggested);
        if (comparison.MeasuredOriginal is { } measured) RemoveSources(measured);
        if (comparison.Suggestion is { } suggestion) comparison.Suggestion = CopySuggestion(suggestion, false);
        comparison.Steps = comparison.Steps.Select(s => s with { BeforeSql = null, AfterSql = null, OriginalPlanJson = null, SuggestedPlanJson = null }).ToList();
    }

    /// <summary>Önálló másolatot készít az átírásról; mentett történetből nem állít vissza élő metaadat-engedélyt.</summary>
    private static SqlRewriteSuggestion CopySuggestion(SqlRewriteSuggestion value, bool includeSources) => value with
    {
        OriginalSql = includeSources ? value.OriginalSql : "",
        SuggestedSql = includeSources ? value.SuggestedSql : "",
        ExperimentalColumns = includeSources ? value.ExperimentalColumns : "",
        MetadataRequirement = null,
        AppliedSteps = value.AppliedSteps.Select(s => CopySuggestion(s, includeSources)).ToArray(),
        ExperimentalBase = value.ExperimentalBase is null ? null : CopySuggestion(value.ExperimentalBase, includeSources),
        ExperimentalChoices = value.ExperimentalChoices.ToArray(),
        RemainingFindings = value.RemainingFindings?.Select(finding => finding.Snapshot()).ToArray()
    };

    /// <summary>A tervcsomópontot és gyermekeit leválasztott, JSON-ba menthető másolattá alakítja.</summary>
    private static HistoryPlanNode CaptureNode(PlanNode node) => new()
    {
        NodeType = node.NodeType,
        RelationName = node.RelationName,
        PlanRows = node.PlanRows,
        ActualRows = node.ActualRows,
        StartupCost = node.StartupCost,
        TotalCost = node.TotalCost,
        ActualTotalTime = node.ActualTotalTime,
        ActualLoops = node.ActualLoops,
        AdditionalProperties = node.AdditionalProperties.ToDictionary(p => p.Key, p => p.Value.Clone()),
        FilterExpressionSignatures = node.FilterExpressionSignatures.ToList(),
        Children = node.Children.Select(CaptureNode).ToList()
    };

    /// <summary>A mentett tervcsomópontból és gyermekeiből új futásidejű tervfát épít.</summary>
    private static PlanNode RestoreNode(HistoryPlanNode node)
    {
        var result = new PlanNode
        {
            NodeType = node.NodeType,
            RelationName = node.RelationName,
            PlanRows = node.PlanRows,
            ActualRows = node.ActualRows,
            StartupCost = node.StartupCost,
            TotalCost = node.TotalCost,
            ActualTotalTime = node.ActualTotalTime,
            ActualLoops = node.ActualLoops,
            Children = node.Children.Select(RestoreNode).ToList()
        };
        foreach (var property in node.AdditionalProperties) result.AdditionalProperties.Add(property.Key, property.Value.Clone());
        result.FilterExpressionSignatures.UnionWith(node.FilterExpressionSignatures);
        return result;
    }

    private static readonly HashSet<string> NonExpressionProperties = new(StringComparer.Ordinal)
    {
        "Join Type", "Index Name", "Schema", "Alias", "Strategy", "Partial Mode", "Scan Direction", "Sort Method",
        "Sort Space Type", "Parent Relationship", "Operation", "CTE Name", "Subplan Name"
    };
    /// <summary>Csak az engedélyezett leíró mezőket és mérőszámokat hagyja meg; a terv kifejezésszövegeit törli.</summary>
    private static void RemoveNodeSources(HistoryPlanNode node)
    {
        node.FilterExpressionSignatures.Clear();
        foreach (var property in node.AdditionalProperties.ToArray())
            if (property.Value.ValueKind is not (JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null)
                && !NonExpressionProperties.Contains(property.Key)) node.AdditionalProperties.Remove(property.Key);
        foreach (var child in node.Children) RemoveNodeSources(child);
    }

    /// <summary>A belső tervmodellből olvasható EXPLAIN JSON-t állít elő akkor is, ha az eredeti nyers forrás nincs meg.</summary>
    private static string ToExplainJson(ExecutionPlan plan)
    {
        Dictionary<string, object?> Node(PlanNode node)
        {
            var result = node.AdditionalProperties.ToDictionary(p => p.Key, p => (object?)p.Value);
            result["Node Type"] = node.NodeType;
            void Set(string key, object? value) { if (value is not null) result[key] = value; }
            Set("Relation Name", node.RelationName); Set("Plan Rows", node.PlanRows); Set("Actual Rows", node.ActualRows);
            Set("Startup Cost", node.StartupCost); Set("Total Cost", node.TotalCost); Set("Actual Total Time", node.ActualTotalTime);
            Set("Actual Loops", node.ActualLoops);
            if (node.Children.Count > 0) result["Plans"] = node.Children.Select(Node).ToArray();
            return result;
        }
        var root = new Dictionary<string, object?> { ["Plan"] = Node(plan.Root) };
        if (plan.PlanningTime is { } planning) root["Planning Time"] = planning;
        if (plan.ExecutionTime is { } execution) root["Execution Time"] = execution;
        if (plan.JitTime is { } jit) root["JIT"] = new { Timing = new { Total = jit } };
        return JsonSerializer.Serialize(new[] { root });
    }
}
