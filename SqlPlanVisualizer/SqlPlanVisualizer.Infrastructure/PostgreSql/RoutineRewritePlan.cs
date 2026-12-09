using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Kompatibilitási adapter a korábbi SELECT-mérési modellhez. A módosító definíciót a közös rutin-előkészítő állítja elő.</summary>
public sealed record RoutineRewritePlan(RoutineUpdateRequest Update, SqlRewriteSuggestion Suggestion)
{
    public static RoutineRewritePlan? Create(DatabaseRoutine routine, string definition, IReadOnlyList<string> values)
    {
        var preparation = RoutineSqlPreparation.Parse(definition);
        var symbolic = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(preparation.BodySql);
        if (symbolic is null) return null;
        var fullPlan = new RoutineOptimizationPlanner().Prepare(new(routine, definition));
        if (!fullPlan.HasChanges) return null;
        string replacement = fullPlan.ReplacementDefinition;
        var steps = new List<SqlRewriteSuggestion>();
        string current = preparation.BuildSql(values);
        foreach (var step in symbolic.AppliedSteps.Count == 0 ? new[] { symbolic } : symbolic.AppliedSteps)
        {
            string suggested = preparation.BuildSql(values, step.SuggestedSql);
            // A konkrét tesztváltozat ugyanazzal a szabállyal újragenerálható legyen a mérési előellenőrzésben is.
            // Az AST-visszaolvasás az egymásba ágyazott AND-ok zárójeleit normalizálhatja.
            var measuredStep = SqlRewriteRuleFactory.CreateDefault().SelectMany(r => r.Suggest(current))
                .FirstOrDefault(s => s.RuleId == step.RuleId && Normalize(s.SuggestedSql) == Normalize(suggested))
                ?? throw new InvalidOperationException("Ez az átírás a megadott paraméterekkel nem készíthető elő rutinmódosításhoz.");
            steps.Add(measuredStep);
            current = measuredStep.SuggestedSql;
        }
        var measured = steps.Count == 1 ? steps[0] : symbolic with
        {
            OriginalSql = steps[0].OriginalSql, SuggestedSql = steps[^1].SuggestedSql, AppliedSteps = steps
        };
        return new(new(routine, definition, replacement), measured);
    }

    private static string Normalize(string sql) => RoutineSqlPreparation.Deparse(new PostgreSqlQueryParser().Parse(sql));

    public static void Validate(RoutineUpdateRequest request) => RoutineOptimizationPlanner.ValidateUpdate(request);
}
