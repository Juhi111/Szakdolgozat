using PgSqlParser;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Külön kiválasztandó, jelentésváltozással járó átírások. Nem kerülnek az automatikus szabályok közé.</summary>
public static class ExperimentalRewriteService
{
    private static bool IsWildcardTarget(Node target) => target.ResTarget?.Val?.ColumnRef is { } column && column.Fields.Any(field => field.AStar is not null);

    /// <summary>A kiinduló változat belső csillagkimeneteiről ad tanácsot, de nem szerkeszti a belső oszloplistát.</summary>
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

    public sealed record Candidate(string Key, string Title, string AffectedSql, string Risk);
    /// <summary>Külön másolatokon kipróbálja a választható műveleteket, és a ténylegesen érintett részleteket gyűjti.</summary>
    public static IReadOnlyList<Candidate> Discover(string originalSql, SqlRewriteSuggestion? automatic)
    {
        ParseResult parsed;
        try { parsed = ReadSource(originalSql, automatic); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException) { return []; }
        var candidates = new List<Candidate>();
        foreach (string choice in ExperimentalRewriteChoices.Keys)
        {
            var fragments = new List<string>();
            // Felderítéskor nem kell oszloplistát kitalálni vagy teljes SQL-t előállítani.
            var explanation = ApplyChoice(parsed.Clone(), choice, null, fragments);
            if (explanation is not null)
                candidates.Add(new(choice, ExperimentalRewriteChoices.Title(choice), string.Join("\n", fragments.Distinct()), explanation));
        }
        return candidates;
    }

    /// <summary>A felhasználó választásait egy AST-n egymás után alkalmazza; hiányzó előfordulásnál nincs részleges javaslat.</summary>
    public static SqlRewriteSuggestion Create(string originalSql, SqlRewriteSuggestion? automatic, IReadOnlyList<string> choices, string columns = "")
    {
        if (choices.Count == 0 || choices.Any(c => !ExperimentalRewriteChoices.Keys.Contains(c)))
            throw new ArgumentException("Válassz legalább egy támogatott kísérleti módosítást.");
        var parsed = ReadSource(originalSql, automatic);
        var changes = new List<string>();
        foreach (string choice in choices.Distinct())
        {
            var explanation = ApplyChoice(parsed, choice, columns, null);
            if (explanation is null)
                throw new ArgumentException($"A(z) {ExperimentalRewriteChoices.Title(choice)} módosításhoz nincs támogatott előfordulás a kiinduló SQL-ben. A változat nem készült el.");
            changes.Add(explanation);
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

    /// <summary>Ellenőrzi, hogy az automatikus alap ehhez az eredeti SQL-hez tartozik, majd olvasó SELECT-ként feldolgozza.</summary>
    private static ParseResult ReadSource(string originalSql, SqlRewriteSuggestion? automatic)
    {
        if (automatic is not null && (automatic.IsExperimental || automatic.OriginalSql != originalSql))
            throw new ArgumentException("A kiinduló automatikus javaslat nem ehhez az SQL-hez tartozik.");
        string source = automatic?.SuggestedSql ?? originalSql;
        return new ExplainQueryValidator().ParseValidated(source);
    }

    /// <summary>A választás kulcsát a megfelelő célzott módosításhoz irányítja; affected esetén az érintett SQL-t is gyűjti.</summary>
    private static string? ApplyChoice(ParseResult parsed, string choice, string? columns, List<string>? affected) => choice switch
    {
        "distinct" => RemoveDistinct(parsed.Stmts[0].Stmt.SelectStmt, affected),
        "case" or "prefix" => RewritePredicates(parsed, choice, affected),
        "columns" => ReplaceWildcards(parsed.Stmts[0].Stmt.SelectStmt, columns, affected),
        _ => null
    };

    /// <summary>Csak a legkülső egyszerű DISTINCT-et törli; a visszaadott szöveg jelzi az eredményváltozás kockázatát.</summary>
    private static string? RemoveDistinct(SelectStmt select, List<string>? affected)
    {
        if (select.DistinctClause.Count != 1 || select.DistinctClause[0].NodeCase != Node.NodeOneofCase.None) return null;
        affected?.Add("SELECT DISTINCT … (a legkülső lekérdezés)");
        select.DistinctClause.Clear();
        return "DISTINCT elhagyása: ismétlődő sorok jelenhetnek meg.";
    }

    /// <summary>LOWER/UPPER vagy kezdő % eltávolítását végzi a támogatott feltételeken, és számolja a módosításokat.</summary>
    private static string? RewritePredicates(ParseResult parsed, string choice, List<string>? affected)
    {
        int count = 0;
        foreach (var scope in RewriteAst.QueryScopes(parsed))
            foreach (var slot in RewriteAst.Predicates(scope))
            {
                if (slot.AExpr is not { } expr) continue;
                if (choice == "case" && expr.Kind is A_Expr_Kind.AexprOp or A_Expr_Kind.AexprLike or A_Expr_Kind.AexprIlike &&
                    expr.Lexpr?.FuncCall is { } function && RewriteAst.GetFunctionName(function) is "lower" or "upper" && function.Args.Count == 1 &&
                    RewriteAst.IsColumnReference(function.Args[0]) && function.Over is null && function.AggFilter is null && !function.AggDistinct && function.AggOrder.Count == 0)
                {
                    affected?.Add(slot.Deparse().GetValueOrThrow());
                    expr.Lexpr = function.Args[0].Clone();
                    count++;
                }
                if (choice == "prefix" && expr.Kind == A_Expr_Kind.AexprLike && expr.Name.Count == 1 && expr.Name[0].String?.Sval == "~~" &&
                    RewriteAst.Text(expr.Rexpr, out string pattern) && pattern.StartsWith('%') && pattern.TrimStart('%').Length > 0 && !pattern.Contains('\\'))
                {
                    affected?.Add(slot.Deparse().GetValueOrThrow());
                    expr.Rexpr.AConst.Sval.Sval = pattern.TrimStart('%');
                    count++;
                }
            }
        if (count == 0) return null;
        return choice == "case" ? $"LOWER/UPPER elhagyása {count} feltételben: megváltozhat a kis- és nagybetűk kezelése."
            : $"Kezdő % elhagyása {count} mintában: csak a megadott kezdettel egyező szövegek maradnak.";
    }

    /// <summary>A külső csillagok helyére egyszer illeszti be a kért oszloplistát; a külön felsorolt kifejezések megmaradnak.</summary>
    private static string? ReplaceWildcards(SelectStmt select, string? columns, List<string>? affected)
    {
        var wildcards = select.TargetList.Where(IsWildcardTarget).ToArray();
        if (wildcards.Length == 0) return null;
        foreach (var target in wildcards)
            affected?.Add("SELECT " + string.Join(".", target.ResTarget.Val.ColumnRef.Fields.Select(f => f.AStar is not null ? "*" : PgIdentifier.Quote(f.String.Sval))) + " …");
        if (columns is not null)
        {
            var projection = ReadColumns(columns);
            var targets = new List<Node>();
            bool inserted = false;
            foreach (var target in select.TargetList)
                if (IsWildcardTarget(target))
                {
                    if (!inserted) targets.AddRange(projection.TargetList.Select(n => n.Clone()));
                    inserted = true;
                }
                else targets.Add(target.Clone());
            select.TargetList.Clear();
            select.TargetList.Add(targets);
        }
        return "A külső SELECT csillagai helyére a választott oszlopok kerülnek; a külön kiírt oszlopok és kifejezések megmaradnak. A kihagyott oszlopok eltűnnek, és DISTINCT mellett a sorok száma is változhat.";
    }

    /// <summary>A felhasználói oszloplistát SELECT-ként parzolja, majd minden további SQL-szerkezetet kizár.</summary>
    private static SelectStmt ReadColumns(string columns)
    {
        if (string.IsNullOrWhiteSpace(columns))
            throw new ArgumentException("Add meg, mely oszlopok kerüljenek a * helyére, például: c.id, c.email.");
        var parsed = RewriteAst.Parse("SELECT " + columns);
        if (parsed.Stmts.Count != 1 || parsed.Stmts[0].Stmt.SelectStmt is not { } projection || !IsColumnList(projection))
            throw new ArgumentException("Csak vesszővel elválasztott oszlopneveket adj meg, például: c.customer_id, c.email.");
        return projection;
    }

    /// <summary>Csak egyszerű, alias nélküli oszlophivatkozásokat enged; a beírt szöveg nem tartalmazhat lekérdezési záradékot.</summary>
    private static bool IsColumnList(SelectStmt select) =>
        select.GroupClause.Count == 0 && select.HavingClause is null && select.WindowClause.Count == 0 && select.DistinctClause.Count == 0 &&
        select.LimitOffset is null && select.IntoClause is null && select.LockingClause.Count == 0 && select.ValuesLists.Count == 0 &&
        select.FromClause.Count == 0 && select.WhereClause is null && select.SortClause.Count == 0 && select.LimitCount is null &&
        select.WithClause is null && select.Op == SetOperation.SetopNone && select.TargetList.Count > 0 &&
        select.TargetList.All(n => n.ResTarget is { } target && string.IsNullOrEmpty(target.Name) && RewriteAst.IsColumnReference(target.Val));
}
