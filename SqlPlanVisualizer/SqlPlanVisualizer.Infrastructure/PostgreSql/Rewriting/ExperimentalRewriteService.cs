using PgSqlParser;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Külön kiválasztandó, jelentésváltozással járó átírások. Nem kerülnek az automatikus szabályok közé.</summary>
public static class ExperimentalRewriteService
{
    public static string ChoiceTitle(string choice) => choice switch { "distinct" => "DISTINCT elhagyása", "case" => "LOWER/UPPER elhagyása", "prefix" => "kezdő % elhagyása", "columns" => "SELECT * cseréje oszlopokra", _ => choice };

    private static bool IsWildcardTarget(Node target) => target.ResTarget?.Val?.ColumnRef is { } column && column.Fields.Any(field => field.AStar is not null);

    public static string NestedWildcardAdvice(string originalSql, SqlRewriteSuggestion? automatic)
    {
        try
        {
            var parsed = RewriteAst.Parse(automatic?.SuggestedSql ?? originalSql);
            var outer = parsed.Stmts.Single().Stmt.SelectStmt;
            return RewriteAst.QueryScopes(parsed).Any(scope => !ReferenceEquals(scope, outer) && scope.TargetList.Any(IsWildcardTarget))
                ? "Belső SELECT-ben vagy UNION-ágban is van *. Ott is érdemes felsorolni a szükséges oszlopokat. Ezeket a csillagokat itt nem cseréljük ki: a külső lekérdezés által használt oszlopoknak meg kell maradniuk."
                : "";
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException) { return ""; }
    }

    public static IReadOnlyList<SqlRewriteSuggestion> MeasurementSteps(SqlRewriteSuggestion suggestion)
    {
        if (!suggestion.IsExperimental)
            return suggestion.AppliedSteps.Count > 0 ? suggestion.AppliedSteps : new[] { suggestion };
        var steps = new List<SqlRewriteSuggestion>();
        if (suggestion.ExperimentalBase is { } baseline)
            steps.AddRange(MeasurementSteps(baseline));
        string current = suggestion.ExperimentalBase?.SuggestedSql ?? suggestion.OriginalSql;
        var choices = new List<string>();
        foreach (var choice in suggestion.ExperimentalChoices.Distinct())
        {
            choices.Add(choice);
            var variant = Create(suggestion.OriginalSql, suggestion.ExperimentalBase, choices, suggestion.ExperimentalColumns);
            steps.Add(variant with
            {
                OriginalSql = current,
                Title = ChoiceTitle(choice)
            });
            current = variant.SuggestedSql;
        }
        if (current != suggestion.SuggestedSql)
            throw new InvalidOperationException("A kísérleti lépések nem adják ki a kiválasztott változatot.");
        return steps;
    }
    public sealed record Candidate(string Key, string Title, string AffectedSql, string Risk);
    public static IReadOnlyList<Candidate> Discover(string originalSql, SqlRewriteSuggestion? automatic)
    {
        var candidates = new List<Candidate>();
        foreach (string choice in new[] { "distinct", "case", "prefix", "columns" })
        {
            var fragments = new List<string>();
            try
            {
                var result = CreateCore(originalSql, automatic, [choice], "selected_column", fragments);
                candidates.Add(new(choice, ChoiceTitle(choice), string.Join("\n", fragments.Distinct()), result.Explanation));
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException) { }
        }
        return candidates;
    }
    private static string PredicateSql(Node node)
    {
        var example = RewriteAst.Parse("SELECT 1 WHERE true");
        example.Stmts[0].Stmt.SelectStmt.WhereClause = node.Clone();
        var sql = Parser.Deparse(example).Value;
        if (string.IsNullOrWhiteSpace(sql))
            throw new FormatException("Az érintett SQL-rész nem jeleníthető meg.");
        int position = sql.IndexOf("WHERE ", StringComparison.OrdinalIgnoreCase);
        if (position < 0)
            throw new FormatException("Az érintett feltétel nem jeleníthető meg.");
        return sql[(position + 6)..];
    }
    public static SqlRewriteSuggestion Create(string originalSql, SqlRewriteSuggestion? automatic, IReadOnlyList<string> choices, string columns = "")
        => CreateCore(originalSql, automatic, choices, columns, null);
    private static SqlRewriteSuggestion CreateCore(string originalSql, SqlRewriteSuggestion? automatic, IReadOnlyList<string> choices, string columns, List<string>? affected)
    {
        if (choices.Count == 0 || choices.Any(c => c is not ("distinct" or "case" or "prefix" or "columns")))
            throw new ArgumentException("Válassz legalább egy támogatott kísérleti módosítást.");
        if (automatic is not null && (automatic.IsExperimental || automatic.OriginalSql != originalSql))
            throw new ArgumentException("A kiinduló automatikus javaslat nem ehhez az SQL-hez tartozik.");
        string source = automatic?.SuggestedSql ?? originalSql;
        new ExplainQueryValidator().Validate(source);
        var parsed = RewriteAst.Parse(source);
        var select = parsed.Stmts[0].Stmt.SelectStmt;
        var changes = new List<string>();
        foreach (string choice in choices.Distinct())
        {
            int count = 0;
            if (choice == "distinct" && select.DistinctClause.Count == 1 && select.DistinctClause[0].NodeCase == Node.NodeOneofCase.None)
            {
                affected?.Add("SELECT DISTINCT … (a legkülső lekérdezés)");
                select.DistinctClause.Clear();
                count++;
                changes.Add("DISTINCT elhagyása: ismétlődő sorok jelenhetnek meg.");
            }
            if (choice is "case" or "prefix")
            {
                foreach (var scope in RewriteAst.QueryScopes(parsed))
                    foreach (var slot in RewriteAst.PredicateSlots(scope))
                    {
                        var expr = slot.Node.AExpr;
                        if (expr is null)
                            continue;
                        if (choice == "case" && expr.Kind is A_Expr_Kind.AexprOp or A_Expr_Kind.AexprLike or A_Expr_Kind.AexprIlike &&
                            expr.Lexpr?.FuncCall is { } function && RewriteAst.Name(function) is "lower" or "upper" && function.Args.Count == 1 &&
                            RewriteAst.Column(function.Args[0]) && function.Over is null && function.AggFilter is null && !function.AggDistinct && function.AggOrder.Count == 0)
                        {
                            affected?.Add(PredicateSql(slot.Node));
                            expr.Lexpr = function.Args[0].Clone();
                            count++;
                        }
                        if (choice == "prefix" && expr.Kind == A_Expr_Kind.AexprLike && expr.Name.Count == 1 && expr.Name[0].String?.Sval == "~~" &&
                            RewriteAst.Text(expr.Rexpr, out string pattern) && pattern.StartsWith('%') && pattern.TrimStart('%').Length > 0 && !pattern.Contains('\\'))
                        {
                            affected?.Add(PredicateSql(slot.Node));
                            expr.Rexpr.AConst.Sval.Sval = pattern.TrimStart('%');
                            count++;
                        }
                    }
                if (count > 0)
                    changes.Add(choice == "case" ? $"LOWER/UPPER elhagyása {count} feltételben: megváltozhat a kis- és nagybetűk kezelése." : $"Kezdő % elhagyása {count} mintában: csak a megadott kezdettel egyező szövegek maradnak.");
            }
            if (choice == "columns")
            {
                var wildcards = select.TargetList.Where(IsWildcardTarget).ToArray();
                if (wildcards.Length == 0)
                    throw new ArgumentException("Ehhez a változathoz a legkülső SELECT-ben kell * vagy tábla.* elemnek lennie.");
                foreach (var target in wildcards)
                    affected?.Add("SELECT " + string.Join(".", target.ResTarget.Val.ColumnRef.Fields.Select(f => f.AStar is not null ? "*" : "\"" + f.String.Sval.Replace("\"", "\"\"") + "\"")) + " …");
                if (string.IsNullOrWhiteSpace(columns))
                    throw new ArgumentException("Add meg, mely oszlopok kerüljenek a * helyére, például: c.id, c.email.");
                var projection = RewriteAst.Parse("SELECT " + columns);
                if (projection.Stmts.Count != 1 || projection.Stmts[0].Stmt.SelectStmt is not { } p || p.GroupClause.Count != 0 || p.HavingClause is not null || p.WindowClause.Count != 0 || p.DistinctClause.Count != 0 || p.LimitOffset is not null || p.IntoClause is not null || p.LockingClause.Count != 0 || p.ValuesLists.Count != 0 || p.FromClause.Count != 0 || p.WhereClause is not null || p.SortClause.Count != 0 || p.LimitCount is not null || p.WithClause is not null || p.Op != SetOperation.SetopNone ||
                    p.TargetList.Count == 0 || p.TargetList.Any(n => n.ResTarget is not { } target || !string.IsNullOrEmpty(target.Name) || !RewriteAst.Column(target.Val)))
                    throw new ArgumentException("Csak vesszővel elválasztott oszlopneveket adj meg, például: c.customer_id, c.email.");
                var targets = new List<Node>();
                bool inserted = false;
                foreach (var target in select.TargetList)
                    if (IsWildcardTarget(target))
                    {
                        if (!inserted) targets.AddRange(p.TargetList.Select(n => n.Clone()));
                        inserted = true;
                    }
                    else targets.Add(target.Clone());
                select.TargetList.Clear();
                select.TargetList.Add(targets);
                count++;
                changes.Add("A külső SELECT csillagai helyére a választott oszlopok kerülnek; a külön kiírt oszlopok és kifejezések megmaradnak. A kihagyott oszlopok eltűnnek, és DISTINCT mellett a sorok száma is változhat.");
            }
            if (count == 0)
                throw new ArgumentException($"A(z) {ChoiceTitle(choice)} módosításhoz nincs támogatott előfordulás a kiinduló SQL-ben. A változat nem készült el.");
        }
        var output = Parser.Deparse(parsed);
        if (output.Error is not null || string.IsNullOrWhiteSpace(output.Value))
            throw new FormatException("A kísérleti SQL nem állítható elő.");
        new ExplainQueryValidator().Validate(output.Value);
        return new SqlRewriteSuggestion
        {
            RuleId = "EXPERIMENTAL_REWRITE",
            Title = "Kísérleti SQL-változat — felhasználó által választott módosítások",
            OriginalSql = originalSql,
            SuggestedSql = output.Value,
            Explanation = string.Join("\n", changes),
            Preconditions = "Az eredmény megváltozhat. Ellenőrizd, hogy a változat megfelel-e a feladatnak; gyorsulás nem igazolja a helyességét.",
            IsExperimental = true,
            ExperimentalBase = automatic,
            ExperimentalChoices = choices.Distinct().ToArray(),
            ExperimentalColumns = columns
        };
    }
}
