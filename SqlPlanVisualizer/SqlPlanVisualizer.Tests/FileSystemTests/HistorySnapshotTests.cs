using System.Text.Json;
using System.Text.Json.Nodes;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using Xunit;

namespace SqlPlanVisualizer.Tests.FileSystemTests;

public sealed class HistorySnapshotTests
{
    [Fact]
    public void CaptureDetachesNestedMetadataAndRemainingFindings()
    {
        var original = Analysis();
        var assessment = new FindingAssessment { NodePath = "1", Evidence = [new(EvidenceSource.DatabaseMetadata, "original")] };
        original.SetIndexAssessment(new(DateTimeOffset.UtcNow, "test", [new("t", "index", "description") { Assessment = assessment }], []));
        var remaining = new SqlAnalysisFinding { RuleId = "SELECT_STAR", Title = "original", Assessment = assessment };
        var comparison = Comparison(original);
        comparison = comparison with { Suggestion = comparison.Suggestion with { RemainingFindings = [remaining] } };
        var entry = HistorySnapshot.Capture(original, "select 1", true, comparison);
        remaining.Title = "changed";
        assessment.Evidence.Clear();
        original.IndexAssessment!.Items[0].Assessment!.NodePath = "changed";
        Assert.Equal("1", entry.IndexAssessment!.Items[0].Assessment!.NodePath);
        Assert.Single(entry.IndexAssessment.Items[0].Assessment!.Evidence);
        Assert.Equal("original", Assert.Single(entry.Comparison!.Suggestion!.RemainingFindings!).Title);
        Assert.Single(entry.Comparison.Suggestion.RemainingFindings![0].Assessment!.Evidence);
    }

    [Fact]
    public async Task RoundTrip_RestoresBothTreesExactFindingsAndMeasurementsWithoutDatabase()
    {
        var original = Analysis();
        var comparison = Comparison(original);
        var entry = HistorySnapshot.Capture(original, "select secret_original", true, comparison, "Tesztmérés");
        await WithDirectory(async directory =>
        {
            var service = new AnalysisHistoryService();
            var loaded = await service.LoadAsync(await service.SaveAsync(entry, directory));
            var restored = HistorySnapshot.Restore(loaded);
            Assert.True(restored.Analysis.IsOffline);
            Assert.Equal("Tesztmérés", loaded.Label);
            Assert.Equal("select secret_original", restored.SqlText);
            Assert.Equal(12, restored.Analysis.Pair.Plan.ExecutionTime);
            Assert.Equal(2, restored.Analysis.Pair.Plan.JitTime);
            Assert.Equal("101", restored.Analysis.Pair.Plan.Root.AdditionalProperties["Shared Hit Blocks"].GetRawText());
            var finding = Assert.Single(restored.Analysis.PlanFindings);
            Assert.Same(restored.Analysis.Pair.Plan.Root.Children[0], finding.Node);
            Assert.Same(finding, Assert.Single(restored.Analysis.CombinedFindings).RelatedPlanFinding);
            var result = Assert.IsType<SqlRewriteComparison>(restored.Comparison);
            Assert.Equal(ResultCheckStatus.MatchingRows, result.Execution!.ResultCheck.Status);
            Assert.Equal(10, result.Execution.Benchmark.OriginalMedian);
            Assert.Equal(5, result.Execution.Benchmark.SuggestedMedian);
            Assert.Equal(3, result.Execution.Benchmark.Samples.Count);
            Assert.Equal(MetadataCheckStatus.Passed, result.MetadataCheck.Status);
            Assert.Equal(5, Assert.Single(result.StepMeasurements).AfterMedian);
            Assert.Equal("secret_step_after", Assert.Single(result.StepMeasurements).AfterSql);
            Assert.Equal("secret_step_json_after", Assert.Single(result.StepMeasurements).Execution.SuggestedPlanJson);
            Assert.Equal("Index Scan", result.SuggestedPlan.Root.NodeType);
            Assert.NotSame(original.Pair.Plan.Root, restored.Analysis.Pair.Plan.Root);
        });
    }

    [Fact]
    public void Capture_DetachesMutableFindingsAndPlanBeforeAsynchronousSave()
    {
        var original = Analysis();
        var entry = HistorySnapshot.Capture(original, "select 1", true);
        original.PlanFindings[0].Title = "Megváltozott";
        original.PlanFindings[0].Assessment!.Evidence.Clear();
        original.Pair.Plan.Root.Children.Clear();
        var restored = HistorySnapshot.Restore(entry);
        Assert.Equal("Tervtalálat", restored.Analysis.PlanFindings[0].Title);
        Assert.Single(restored.Analysis.PlanFindings[0].Assessment!.Evidence);
        Assert.Single(restored.Analysis.Pair.Plan.Root.Children);
    }

    [Fact]
    public async Task SourcesOmitted_RemovesNestedSourcesButKeepsPlansAndMeasurementNumbers()
    {
        var original = Analysis();
        var entry = HistorySnapshot.Capture(original, "secret_original", false, Comparison(original));
        await WithDirectory(async directory =>
        {
            var service = new AnalysisHistoryService();
            var path = await service.SaveAsync(entry, directory);
            var text = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("secret_", text);
            var loaded = await service.LoadAsync(path);
            var restored = HistorySnapshot.Restore(loaded);
            Assert.Null(loaded.SqlText);
            Assert.Null(loaded.ExplainJson);
            Assert.Null(loaded.PlanOrigin!.SqlText);
            Assert.Empty(restored.Comparison!.Suggestion.OriginalSql);
            Assert.Empty(restored.Comparison.Suggestion.ExperimentalBase!.SuggestedSql);
            Assert.Empty(restored.Comparison.Suggestion.AppliedSteps[0].SuggestedSql);
            Assert.Empty(restored.Comparison.StepMeasurements[0].AfterSql);
            Assert.Equal(5, restored.Comparison.Execution!.Benchmark.SuggestedMedian);
            Assert.Equal("Seq Scan", restored.Analysis.Pair.Plan.Root.Children[0].NodeType);
            Assert.False(restored.Analysis.Pair.Plan.Root.AdditionalProperties.ContainsKey("Filter"));
            Assert.True(restored.Analysis.Pair.Plan.Root.AdditionalProperties.ContainsKey("Shared Hit Blocks"));
            Assert.Empty(restored.Analysis.Pair.Plan.Root.FilterExpressionSignatures);
        });
        Assert.Equal("secret_origin", original.Pair.Plan.Origin!.SqlText);
        Assert.True(original.Pair.Plan.Root.AdditionalProperties.ContainsKey("Filter"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlanOnly_SerializesAndReopensWithoutInventingSql(bool includeSources)
    {
        var root = new PlanNode { NodeType = "Seq Scan", RelationName = "orders", ActualRows = 10 };
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 0, StatementType = "Nincs SQL" }, new(1, root)), [], []);
        var entry = HistorySnapshot.Capture(result, null, includeSources);
        await WithDirectory(async directory =>
        {
            var service = new AnalysisHistoryService();
            var restored = HistorySnapshot.Restore(await service.LoadAsync(await service.SaveAsync(entry, directory)));
            Assert.True(restored.IsPlanOnly);
            Assert.Null(restored.SqlText);
            Assert.Equal(0, restored.Analysis.Pair.Statement.StatementIndex);
            Assert.Empty(restored.Analysis.SqlFindings);
            Assert.Equal(10, restored.Analysis.Pair.Plan.Root.ActualRows);
        });
    }

    [Fact]
    public async Task SqlOnly_PreservesFindingsAndDoesNotSavePlaceholderAsARealPlan()
    {
        var analysis = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, new() { NodeType = "Nincs terv" })),
            [new() { StatementIndex = 1, RuleId = "SELECT_STAR", Title = "Minden oszlop", SourceOffset = 7 }], []);
        var entry = HistorySnapshot.Capture(analysis, "select * from orders", true, isSqlOnly: true);
        await WithDirectory(async directory =>
        {
            var service = new AnalysisHistoryService();
            var loaded = await service.LoadAsync(await service.SaveAsync(entry, directory));
            var restored = HistorySnapshot.Restore(loaded);
            Assert.True(restored.IsSqlOnly);
            Assert.Null(loaded.Plan);
            Assert.Null(loaded.ExplainJson);
            Assert.Equal(7, Assert.Single(restored.Analysis.SqlFindings).SourceOffset);
        });
    }

    [Fact]
    public void Capture_RejectsComparisonBelongingToDifferentAnalysis()
    {
        Assert.Throws<ArgumentException>(() => HistorySnapshot.Capture(Analysis(), "select 1", true, Comparison(Analysis())));
    }

    [Fact]
    public async Task MeasuredOriginal_PreservesSeparateOriginalTreeAndFindings()
    {
        var original = Analysis();
        var measuredNode = new PlanNode { NodeType = "Index Only Scan", ActualRows = 9 };
        var measuredPlan = new ExecutionPlan(1, measuredNode) { ExecutionTime = 8 };
        var comparison = Comparison(original) with
        {
            MeasuredOriginalPlan = measuredPlan,
            MeasuredOriginalFindings = [new(measuredNode) { RuleId = "MEASURED", Title = "Mért találat" }]
        };
        var entry = HistorySnapshot.Capture(original, "select 1", false, comparison);
        var restored = HistorySnapshot.Restore(entry);
        Assert.Equal("Aggregate", restored.Analysis.Pair.Plan.Root.NodeType);
        Assert.Equal("Index Only Scan", restored.Comparison!.ComparisonOriginalPlan.Root.NodeType);
        Assert.Same(restored.Comparison.ComparisonOriginalPlan.Root, restored.Comparison.ComparisonOriginalFindings[0].Node);
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData("samples")]
    [InlineData("nested_findings")]
    [InlineData("nested_id")]
    [InlineData("missing_steps")]
    [InlineData("step_samples")]
    [InlineData("plan_children")]
    [InlineData("suggestion_steps")]
    public async Task Load_RejectsMalformedExtendedHistory(string corruption)
    {
        var original = Analysis();
        var entry = HistorySnapshot.Capture(original, "select 1", true, Comparison(original));
        await WithDirectory(async directory =>
        {
            var service = new AnalysisHistoryService();
            var path = await service.SaveAsync(entry, directory);
            var json = JsonNode.Parse(await File.ReadAllTextAsync(path))!;
            if (corruption == "samples") json["Comparison"]!["Samples"] = new JsonArray();
            if (corruption == "nested_findings") json["Comparison"]!["Suggested"]!.AsObject().Remove("PlanFindings");
            if (corruption == "nested_id") json["Comparison"]!["Suggested"]!.AsObject().Remove("Id");
            if (corruption == "missing_steps") json["Comparison"]!.AsObject().Remove("Steps");
            if (corruption == "step_samples") json["Comparison"]!["Steps"]![0]!["Samples"] = new JsonArray();
            if (corruption == "plan_children") json["Plan"]!["Root"]!["Children"] = null;
            if (corruption == "suggestion_steps") json["Comparison"]!["Suggestion"]!["AppliedSteps"] = null;
            await File.WriteAllTextAsync(path, json.ToJsonString());
            await Assert.ThrowsAsync<JsonException>(() => service.LoadAsync(path));
        });
    }

    [Fact]
    public async Task LegacyHistoryWithoutStoredTree_RemainsReadable()
    {
        await WithDirectory(async directory =>
        {
            var service = new AnalysisHistoryService();
            var entry = new AnalysisHistoryEntry
            {
                StatementIndex = 1,
                PlanIndex = 1,
                ExplainJson = "[{\"Plan\":{\"Node Type\":\"Result\"}}]",
                SqlText = "select 1"
            };
            var restored = HistorySnapshot.Restore(await service.LoadAsync(await service.SaveAsync(entry, directory)));
            Assert.Equal("Result", restored.Analysis.Pair.Plan.Root.NodeType);
            Assert.Null(restored.Comparison);
        });
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Pdf_ExportsSavedComparisonWithAndWithoutSources(bool includeSources, bool technical)
    {
        var original = Analysis();
        var entry = HistorySnapshot.Capture(original, "secret_original", includeSources, Comparison(original));
        await WithDirectory(async directory =>
        {
            string path = Path.Combine(directory, "report.pdf");
            new PdfService().SaveHistoryToPdf(entry, path, technical);
            var bytes = await File.ReadAllBytesAsync(path);
            Assert.True(bytes.Length > 1000);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pdf_ExportsStandaloneSqlOrPlan(bool sqlOnly)
    {
        var analysis = new CombinedAnalysisResult(new(new() { StatementIndex = sqlOnly ? 1 : 0 }, new(1, new() { NodeType = "Seq Scan" })), [], []);
        var entry = HistorySnapshot.Capture(analysis, sqlOnly ? "select 1" : null, false, isSqlOnly: sqlOnly);
        await WithDirectory(async directory =>
        {
            string path = Path.Combine(directory, "standalone.pdf");
            new PdfService().SaveHistoryToPdf(entry, path, true);
            Assert.True((await File.ReadAllBytesAsync(path)).Length > 1000);
        });
    }

    private static CombinedAnalysisResult Analysis()
    {
        var scan = new PlanNode { NodeType = "Seq Scan", RelationName = "orders", ActualRows = 100, ActualLoops = 1 };
        var root = new PlanNode { NodeType = "Aggregate", ActualRows = 1, Children = [scan] };
        root.AdditionalProperties["Shared Hit Blocks"] = JsonSerializer.SerializeToElement(101);
        root.AdditionalProperties["Filter"] = JsonSerializer.SerializeToElement("secret_filter");
        root.FilterExpressionSignatures.Add("secret_signature");
        var plan = new ExecutionPlan(1, root)
        {
            ExecutionTime = 12,
            PlanningTime = 1,
            JitTime = 2,
            Origin = new() { Source = PlanSourceKind.Database, Mode = PlanCaptureMode.Actual, CapturedAt = DateTimeOffset.UtcNow, SqlText = "secret_origin" }
        };
        var finding = new PlanAnalysisFinding(scan)
        {
            PlanIndex = 1,
            RuleId = "SCAN",
            Title = "Tervtalálat",
            Assessment = new() { Evidence = [new(EvidenceSource.MeasuredPlan, "Mért adat", 100)] }
        };
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, plan), [], [finding]);
        result.CombinedFindings.Add(new()
        {
            RuleId = "COMBINED",
            Title = "Kapcsolt",
            Description = "Leírás",
            Recommendation = "Javaslat",
            SqlObservation = "SQL-megfigyelés",
            PlanObservation = "Tervmegfigyelés",
            RelatedPlanFinding = finding
        });
        return result;
    }

    private static SqlRewriteComparison Comparison(CombinedAnalysisResult original)
    {
        var step = new SqlRewriteSuggestion
        {
            RuleId = "OR_TO_IN_REWRITE",
            Title = "Összevonás",
            OriginalSql = "secret_step_original",
            SuggestedSql = "secret_step_suggested",
            Explanation = "Magyarázat",
            Preconditions = "Feltételek"
        };
        var suggestion = step with
        {
            OriginalSql = "secret_original",
            SuggestedSql = "secret_suggested",
            AppliedSteps = [step],
            ExperimentalBase = step,
            ExperimentalColumns = "secret_columns"
        };
        var samples = new[] { new BenchmarkSample(1, true, 10, 5), new BenchmarkSample(2, false, 11, 6), new BenchmarkSample(3, true, 9, 4) };
        var execution = new RewriteExecutionReport(new(ResultCheckStatus.MatchingRows, "A sorok egyeztek.", 100, 100),
            new(samples), "secret_json_original", "secret_json_suggested", DateTimeOffset.UtcNow);
        return new(original, suggestion, new(1, new() { NodeType = "Index Scan", ActualRows = 100 }), [], [], new() { StatementIndex = 1 })
        {
            Execution = execution,
            MetadataCheck = new(MetadataCheckStatus.Passed, "Ellenőrizve"),
            StepMeasurements = [new(1, "Összevonás", "secret_step_before", "secret_step_after", execution with { SuggestedPlanJson = "secret_step_json_after" })]
        };
    }

    private static async Task WithDirectory(Func<string, Task> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "history-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { await action(directory); }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
