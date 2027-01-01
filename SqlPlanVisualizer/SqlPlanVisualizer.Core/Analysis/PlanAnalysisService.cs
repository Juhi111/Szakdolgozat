using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Analysis
{
    /// <summary>A terv fáját bejárva csomóponti megfigyeléseket és teljes tervre vonatkozó időértékelést készít.</summary>
    public class PlanAnalysisService
    {
        private readonly List<IPlanAnalysisRule> _rules;

        /// <summary>Rögzíti az induláskor összeállított tervszabályokat; a sorrendjük az elemzésben megmarad.</summary>
        public PlanAnalysisService(IEnumerable<IPlanAnalysisRule> rules)
        {
            ArgumentNullException.ThrowIfNull(rules);
            _rules = rules.ToList();
        }

        /// <summary>Megőrzi az eredeti tervsorszámokat, és a csomóponti találatokhoz hozzáadja a tervezési/JIT-idő megfigyeléseit.</summary>
        public List<PlanAnalysisFinding> AnalyzePlans(IEnumerable<ExecutionPlan> plans)
        {
            ArgumentNullException.ThrowIfNull(plans);
            var findings = new List<PlanAnalysisFinding>();
            foreach (var plan in plans)
            {
                var nodeFindings = Analyze(new[] { plan.Root });
                foreach (var finding in nodeFindings)
                    finding.PlanIndex = plan.PlanIndex;
                findings.AddRange(nodeFindings);
                findings.AddRange(PlanTimingAnalysis.Analyze(plan));
            }
            return findings;
        }

        /// <summary>Mélységi bejárással minden csomópontra lefuttatja a szabályokat; a szülő és a stabil útvonal is elérhető marad.</summary>
        public List<PlanAnalysisFinding> Analyze(IEnumerable<PlanNode> roots)
        {
            ArgumentNullException.ThrowIfNull(roots);

            var findings = new List<PlanAnalysisFinding>();
            int planIndex = 1;

            foreach (var root in roots)
            {
                var stack = new Stack<PlanAnalysisContext>();
                stack.Push(new PlanAnalysisContext(root, planIndex));

                while (stack.Count > 0)
                {
                    var context = stack.Pop();
                    var node = context.Node;

                    foreach (var rule in _rules)
                    {
                        foreach (var finding in rule.Analyze(node, context))
                        {
                            finding.PlanIndex = context.PlanIndex;
                            finding.Assessment ??= new FindingAssessment
                            {
                                InclusiveTimePerLoopMs = node.ActualTotalTime is double ms && double.IsFinite(ms) && ms >= 0 ? ms : null,
                                Evidence = [new(node.ActualLoops is > 0 ? EvidenceSource.MeasuredPlan : EvidenceSource.EstimatedPlan, finding.Description)]
                            };
                            finding.Assessment.NodePath = context.NodePath;
                            findings.Add(finding);
                        }
                    }

                    for (int i = node.Children.Count - 1; i >= 0; i--)
                    {
                        var childContext = new PlanAnalysisContext(
                            node.Children[i], context.PlanIndex, context)
                        {
                            NodePath = $"{context.NodePath}.{i + 1}"
                        };

                        stack.Push(childContext);
                    }
                }

                planIndex++;
            }

            return findings;
        }
    }
}
