using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Analysis;

/// <summary>A teljes lekérdezés tervezési és JIT-idejét értékeli; a csomópontidőket nem adja össze futásidővé.</summary>
public static class PlanTimingAnalysis
{
    private const double MinimumReportedMilliseconds = 10, MinimumPlanningShare = 0.25, MinimumJitShare = 0.20;

    /// <summary>Csak érvényes mért időből jelez számottevő tervezési vagy JIT-részarányt; a párhuzamos JIT-adatot kihagyja.</summary>
    public static IEnumerable<PlanAnalysisFinding> Analyze(ExecutionPlan plan)
    {
        if (plan.ExecutionTime is not double execution || !double.IsFinite(execution) || execution <= 0)
            yield break;
        if (plan.PlanningTime is double planning && double.IsFinite(planning) && planning >= MinimumReportedMilliseconds &&
            double.IsFinite(planning + execution) && planning / (planning + execution) >= MinimumPlanningShare)
            yield return Create(plan, "HIGH_PLANNING_SHARE", "A tervezés az idő jelentős részét igényli",
                $"A tervezés során az adatbázis kiválasztja a végrehajtás módját. Tervezés: {planning:N3} ms; végrehajtás: {execution:N3} ms. A tervezés aránya e két szakasz összegében {planning / (planning + execution):P1}. Ez nem tartalmazza a hálózati és felületi időt.",
                "Gyakran ismételt lekérdezésnél vizsgáld meg az előkészített utasítás lehetőségét és a lekérdezés összetettségét. A paraméterezett terv nem minden adateloszlásnál előnyös; mérj összehasonlítható körülmények között.", planning, "Planning Time");
        if (!HasParallelWork(plan.Root) && plan.JitTime is double jit && double.IsFinite(jit) && jit >= MinimumReportedMilliseconds && jit <= execution && jit / execution >= MinimumJitShare)
            yield return Create(plan, "HIGH_JIT_SHARE", "A JIT fordítás számottevő időt igényelt",
                $"A JIT a lekérdezés egyes műveleteihez futás közben gépi kódot készít. A fordítás {jit:N3} ms volt a {execution:N3} ms végrehajtási időn belül ({jit / execution:P1}). Ezt nem adjuk még egyszer a futásidőhöz. Párhuzamos dolgozók idejét nem összegezzük hozzá.",
                "Ugyanabban a tesztkörnyezetben hasonlítsd össze a futást bekapcsolt és kikapcsolt JIT mellett. A fordítás költsége önmagában nem bizonyítja, hogy JIT nélkül gyorsabb lenne a lekérdezés.", jit, "JIT Timing Total");
    }
    /// <summary>A teljes részfában keres párhuzamos végrehajtást, mert a dolgozók összeadott ideje nem falióra-idő.</summary>
    private static bool HasParallelWork(PlanNode node) => node.NodeType is "Gather" or "Gather Merge" ||
        node.AdditionalProperties.TryGetValue("Parallel Aware", out var aware) && aware.ValueKind == System.Text.Json.JsonValueKind.True ||
        node.AdditionalProperties.TryGetValue("Workers", out var workers) && workers.ValueKind == System.Text.Json.JsonValueKind.Array && workers.GetArrayLength() > 0 ||
        node.Children.Any(HasParallelWork);

    /// <summary>Az egész tervre vonatkozó időmegfigyelést a gyökérhez és a felhasznált mérési mezőkhöz köti.</summary>
    private static PlanAnalysisFinding Create(ExecutionPlan p, string id, string title, string description, string recommendation, double time, string field) => new(p.Root)
    {
        PlanIndex = p.PlanIndex,
        RuleId = id,
        Title = title,
        Description = description,
        Recommendation = recommendation,
        Assessment = new()
        {
            NodePath = "1",
            Evidence = [new(EvidenceSource.MeasuredPlan, field, time, "ms"), new(EvidenceSource.MeasuredPlan, "Execution Time", p.ExecutionTime, "ms")]
        }
    };
}
