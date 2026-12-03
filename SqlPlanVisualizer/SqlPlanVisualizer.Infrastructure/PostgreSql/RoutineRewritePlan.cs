using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>A mentendő törzs az eredeti paraméterekkel készül; a tesztértékek csak a mérési SQL-be kerülnek.</summary>
public sealed record RoutineRewritePlan(RoutineUpdateRequest Update, SqlRewriteSuggestion Suggestion)
{
    public static RoutineRewritePlan? Create(DatabaseRoutine routine, string definition, IReadOnlyList<string> values)
    {
        var preparation = RoutineSqlPreparation.Parse(definition);
        var symbolic = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(preparation.BodySql);
        if (symbolic is null) return null;
        string replacement = BuildReplacement(routine, definition, symbolic.SuggestedSql);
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

    public static void Validate(RoutineUpdateRequest request)
    {
        var preparation = RoutineSqlPreparation.Parse(request.OriginalDefinition);
        var symbolic = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(preparation.BodySql);
        if (symbolic is null || request.ReplacementDefinition != BuildReplacement(request.Routine, request.OriginalDefinition, symbolic.SuggestedSql))
            throw new InvalidOperationException("A módosító definíció nem állítható elő az eredeti rutinból. Készíts új elemzést.");
    }

    private static string BuildReplacement(DatabaseRoutine routine, string definition, string body)
    {
        var parsed = new PostgreSqlQueryParser().Parse(definition);
        var function = parsed.Stmts.Single().Stmt.CreateFunctionStmt;
        if (function.Funcname.Count != 2 || function.Funcname[0].String.Sval != routine.Schema ||
            function.Funcname[1].String.Sval != routine.Name || (function.IsProcedure ? "p" : "f") != routine.Kind)
            throw new InvalidOperationException("A definíció nem a kiválasztott rutinhoz tartozik.");
        function.Replace = true;
        function.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval =
            "\n" + SqlDisplayFormatter.Format(body).Trim() + "\n";
        return RoutineSqlPreparation.Deparse(parsed);
    }
}
