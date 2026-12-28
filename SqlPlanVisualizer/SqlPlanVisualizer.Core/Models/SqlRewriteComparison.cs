using SqlPlanVisualizer.Core.Visualization;

namespace SqlPlanVisualizer.Core.Models;

/// <summary>Az eredeti elemzés és egy külön lekért, önállóan elemzett javaslat.</summary>
public sealed record SqlRewriteComparison(CombinedAnalysisResult Original, SqlRewriteSuggestion Suggestion,
    ExecutionPlan SuggestedPlan, IReadOnlyList<SqlAnalysisFinding> SqlFindings, IReadOnlyList<PlanAnalysisFinding> PlanFindings, SqlStatementSummary SuggestedStatement)
{
    public string DisplayTimingAssessment => Execution is null ? TimingSummary : Execution.Benchmark.BriefAssessment(Execution.ResultCheck, Suggestion.IsExperimental);
    public string StepImpactSummary => RewriteImpact.Summary(StepMeasurements);
    public IReadOnlyList<RewriteImpact> RankedSteps => RewriteImpact.Create(StepMeasurements);
    public CombinedAnalysisResult OriginalVisualization => new(new(Original.Pair.Statement, ComparisonOriginalPlan), Original.SqlFindings, ComparisonOriginalFindings);
    public CombinedAnalysisResult SuggestedVisualization => new(new(SuggestedStatement, SuggestedPlan), SqlFindings, PlanFindings);
    public IReadOnlyList<RewriteStepMeasurement> StepMeasurements { get; init; } = Array.Empty<RewriteStepMeasurement>();
    public string PerformanceAssessment => Execution is null ? string.Empty : Execution.ResultCheck.BothEmpty
        ? Execution.Benchmark.BriefAssessment(Execution.ResultCheck, Suggestion.IsExperimental) : Suggestion.IsExperimental
        ? "Kísérleti változat — a gyorsulás nem dönti el, hogy megfelel-e az eredeti feladatnak. " + Execution.Benchmark.Summary
        : Execution.Benchmark.Assess(Execution.ResultCheck);
    public RewriteExecutionReport? Execution
    {
        get; init;
    }
    public ExecutionPlan? MeasuredOriginalPlan
    {
        get; init;
    }
    public IReadOnlyList<PlanAnalysisFinding>? MeasuredOriginalFindings
    {
        get; init;
    }
    public ExecutionPlan ComparisonOriginalPlan => MeasuredOriginalPlan ?? Original.Pair.Plan;
    public IReadOnlyList<PlanAnalysisFinding> ComparisonOriginalFindings => MeasuredOriginalFindings ?? Original.PlanFindings;
    public string BenchmarkMethod => Execution?.Benchmark.Method ?? string.Empty;
    public SqlPlanVisualizer.Core.Models.Database.RewriteMetadataCheck MetadataCheck { get; init; } = SqlPlanVisualizer.Core.Models.Database.RewriteMetadataCheck.NotChecked();
    /// <summary>Rövid felületi értékelés; a részletes mérési körülmények külön megmaradnak.</summary>
    public string TimingSummary
    {
        get
        {
            if (Execution is not null)
                return Execution.ResultCheck.BothEmpty ? Execution.Benchmark.BriefAssessment(Execution.ResultCheck, Suggestion.IsExperimental) : Execution.Benchmark.Summary;
            if (Original.Pair.Plan.Origin?.Mode != PlanCaptureMode.Actual || SuggestedPlan.Origin?.Mode != PlanCaptureMode.Actual)
                return "A futásidők összehasonlításához mindkét változathoz futtatás és mérés szükséges.";
            if (Original.ExecutionTime is not double before || SuggestedPlan.ExecutionTime is not double after ||
                !double.IsFinite(before) || !double.IsFinite(after) || before <= 0 || after <= 0)
                return "Nincs elegendő futásidőadat az összehasonlításhoz.";
            double ratio = Math.Max(before, after) / Math.Min(before, after);
            string result = Math.Round(ratio, 2) == 1 ? "A két változat futásideje közel azonos volt."
                : !double.IsFinite(ratio) ? (before > after ? "A javasolt változat rövidebb ideig futott." : "A javasolt változat hosszabb ideig futott.")
                : $"A javasolt változat {ratio:N2}× {(before > after ? "gyorsabb" : "lassabb")} volt.";
            return result + " Egyetlen mérési pár eredménye.";
        }
    }

    public string TimingAssessment
    {
        get
        {
            if (Execution is not null)
                return (Execution.ResultCheck.BothEmpty ? Execution.Benchmark.Assess(Execution.ResultCheck) : Execution.Benchmark.Summary) + " " + Execution.Benchmark.Method;
            if (Original.Pair.Plan.Origin?.Mode != PlanCaptureMode.Actual || SuggestedPlan.Origin?.Mode != PlanCaptureMode.Actual)
                return "Futásiidő-arányt csak két mért tervből számítunk. A becsült költség nem milliszekundum.";
            if (Original.ExecutionTime is not double before || SuggestedPlan.ExecutionTime is not double after ||
                !double.IsFinite(before) || !double.IsFinite(after) || before <= 0 || after <= 0)
                return "Nincs két pozitív, érvényes futásiidő-adat az arány kiszámításához.";
            return $"Eredeti / javasolt futásidő: {before / after:N2}. Ez két külön időpontban végzett mérés; " +
                "a gyorsítótár, terhelés, adatok, indexek és szerverbeállítások eltérhettek. Nem bizonyít tartós gyorsulást.";
        }
    }
    public string EquivalenceStatus => Suggestion.IsExperimental && Execution?.ResultCheck.Status == ResultCheckStatus.Different
        ? "Az eredmény megváltozott. A kiválasztott módosítások ezt okozhatják; neked kell eldöntened, hogy az új eredmény megfelel-e a feladatnak. " + Execution.ResultCheck.Description
        : Execution?.ResultCheck.Description ?? "Az eredményazonosság nincs ellenőrizve. A sorok számának egyezése sem bizonyítja azt.";
}
