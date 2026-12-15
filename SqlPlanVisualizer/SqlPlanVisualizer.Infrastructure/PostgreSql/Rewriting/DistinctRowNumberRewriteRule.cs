using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A teljes eredeti lekérdezést beágyazza, majd rendezés és lapozás előtt eltávolítja az ismétlődő kimeneti sorokat.</summary>
public sealed class DistinctRowNumberRewriteRule(IEnumerable<DatabaseTableMetadata>? tables = null) : PostgreSqlRewriteRule
{
    private readonly IReadOnlyList<DatabaseTableMetadata> _tables = tables?.ToArray() ?? [];
    public const string Id = "DISTINCT_ROW_NUMBER_REWRITE";
    public override RewriteOutput Output => RewriteOutput.Alternative;

    public override IReadOnlyList<SqlRewriteSuggestion> Suggest(string sql)
    {
        ParseResult parsed;
        try
        {
            parsed = ReadInput(sql);
        }
        catch (FormatException) { return []; }
        if (parsed.Stmts.Count != 1 || parsed.Stmts[0].Stmt.SelectStmt is not { } original ||
            RewriteAst.QueryScopes(parsed).Count == 0 || !PlainDistinct(original))
            return [];
        if (new[] { original.LimitCount, original.LimitOffset }.Any(n => n is not null &&
            RewriteAst.Contains(n, x => x is SubLink)))
            return [];
        bool metadata = original.TargetList.Any(t => t.ResTarget?.Val?.ColumnRef?.Fields.LastOrDefault()?.AStar is not null);
        if (metadata)
        {
            original = original.Clone();
            if (!DistinctStarExpansion.Expand(original, _tables, RewriteAst.CteNames(parsed)))
                return [];
        }
        var names = original.TargetList.Select(t => OutputName(t.ResTarget)).ToArray();
        if (names.Length == 0 || names.Any(n => n is null))
            return [];
        // A csillag kibontásához a megfelelő lekérdezési szint teljes kimeneti metaadata kell, nem csak az elérhető oszlopok.
        if (original.TargetList.Any(t => t.ResTarget is null ||
            RewriteAst.Contains(t.ResTarget.Val, n => n is A_Star)))
            return [];
        // Változó értékű vagy mellékhatásos kifejezést nem alakítunk át egyenértékűnek feltételezett változattá.
        if (RewriteAst.Contains(parsed, n => n is FuncCall f && !SafeFunction(f)))
            return [];

        var orders = new List<Node>();
        foreach (var item in original.SortClause)
        {
            if (item.SortBy is not { } sort)
                return [];
            int index = SortIndex(sort.Node, original, names!);
            if (index < 0)
                return [];
            var copy = item.Clone();
            copy.SortBy.Node = Column(index);
            orders.Add(copy);
        }
        var input = original.Clone();
        input.DistinctClause.Clear();
        input.SortClause.Clear();
        input.LimitCount = null;
        input.LimitOffset = null;
        input.LimitOption = RewriteAst.Parse("SELECT 1").Stmts[0].Stmt.SelectStmt.LimitOption;
        var cols = string.Join(", ", Enumerable.Range(0, names.Length).Select(i => Quote($"__spv_col_{i}")));
        var output = string.Join(", ", names.Select((name, i) => $"{Quote($"__spv_col_{i}")} AS {Quote(name!)}"));
        var candidate = RewriteAst.Parse($"WITH __spv_input ({cols}) AS MATERIALIZED (SELECT 1), " +
            $"__spv_ranked AS (SELECT {cols}, pg_catalog.row_number() OVER (PARTITION BY {cols}) AS __spv_rn FROM __spv_input) " +
            $"SELECT {output} FROM __spv_ranked WHERE __spv_rn = 1");
        var replacement = candidate.Stmts[0].Stmt.SelectStmt;
        replacement.WithClause.Ctes[0].CommonTableExpr.Ctequery = new Node { SelectStmt = input };
        replacement.SortClause.Add(orders);
        replacement.LimitCount = original.LimitCount?.Clone();
        replacement.LimitOffset = original.LimitOffset?.Clone();
        replacement.LimitOption = original.LimitOption;
        var generated = Parser.Deparse(candidate);
        if (generated.Error is not null || string.IsNullOrWhiteSpace(generated.Value))
            return [];
        RewriteAst.Parse(generated.Value);
        return [new SqlRewriteSuggestion
        {
            RuleId = Id,
            IsAlternative = true,
            RequiresRelationalMetadata = metadata,
            OriginalSql = sql,
            SuggestedSql = generated.Value,
            Title = "DISTINCT helyett sorszámozás – mérhető alternatíva",
            Explanation = "Az első CTE megőrzi a lekérdezés JOIN-jait, szűréseit, csoportosítását, alkérdéseit és kimeneti kifejezéseit. " +
                "A materializált köztes eredményben minden kimeneti értéket egyszer számítunk ki. A következő lépés minden kimeneti oszlop együttes értéke alapján sorszámoz; " +
                "a külső SELECT csoportonként egy sort tart meg, a NULL-ismétlődéseket is összevonva. A technikai oszlopok nem kerülnek a kimenetbe. " +
                "Az eredeti rendezés, LIMIT/OFFSET vagy FETCH csak ezután érvényesül. Nem legfrissebb vagy legjobb sort választunk. " +
                "A materializálás, WindowAgg és rendezés többletmunkát is okozhat: a gyorsulást a mérés döntse el.",
            Preconditions = "PostgreSQL 12 vagy újabb szükséges a MATERIALIZED CTE-hez. A kimeneti kifejezéseket explicit felsorolásban várjuk; " +
                "EXTRACT és összetett, nem egyértelmű nevű kifejezés esetén adj AS oszlopnevet. DISTINCT ON, fel nem oldható csillagkimenet, zárolás, adatot módosító CTE és ismeretlen vagy változó eredményű függvény nem támogatott. " +
                "Teljes rendezés nélkül a LIMIT/OFFSET által kiválasztott sorok és az azonos rendezési kulcsú sorok sorrendje eltérhet. " +
                "A beépített függvények szokásos jelentését feltételezzük. Az eredményazonosságot és a futásidőt külön ellenőrizd."
        }];
    }

    private static bool PlainDistinct(SelectStmt s) => s.Op == SetOperation.SetopNone &&
        s.DistinctClause.Count == 1 && s.DistinctClause[0].NodeCase == Node.NodeOneofCase.None;

    // Az ismeretlen függvény lehet változó értékű vagy mellékhatásos; a neve önmagában nem igazolja a biztonságát.
    private static bool SafeFunction(FuncCall f) => RewriteAst.Name(f) is
        "count" or "sum" or "avg" or "min" or "max" or "bool_and" or "bool_or" or "every" or
        "array_agg" or "string_agg" or "jsonb_agg" or "jsonb_build_object" or "jsonb_build_array" or
        "lower" or "upper" or "length" or "char_length" or "octet_length" or "btrim" or "ltrim" or "rtrim" or
        "concat" or "concat_ws" or "substring" or "substr" or "replace" or "left" or "right" or
        "abs" or "round" or "ceil" or "ceiling" or "floor" or "trunc" or "mod" or "power" or
        "date_trunc" or "date_part" or "extract" or "to_char" or "make_date" or
        "row_number" or "rank" or "dense_rank" or "lag" or "lead" or "first_value" or "last_value" or "ntile" or
        "generate_series" or "unnest";

    private static string? OutputName(ResTarget? target)
    {
        if (target is null)
            return null;
        if (!string.IsNullOrEmpty(target.Name))
            return target.Name;
        var value = target.Val;
        if (RewriteAst.Column(value))
            return value.ColumnRef.Fields.Last().String.Sval;
        if (value?.FuncCall is { } function)
        {
            string? name = function.Funcname.LastOrDefault()?.String?.Sval;
            // Az EXTRACT alapértelmezett oszlopneve szerververziótól függ. A helyi parser nem a szerver verzióját használja.
            return name == "extract" ? null : name;
        }
        if (value?.AExpr?.Kind == A_Expr_Kind.AexprNullif)
            return "nullif";
        if (value?.AConst is not null || value?.AExpr is not null || value?.BoolExpr is not null)
            return "?column?";
        if (value?.CoalesceExpr is not null)
            return "coalesce";
        // A castok, CASE-ek, allekérdezések és összetett mezők implicit elnevezése PostgreSQL-specifikus.
        return null;
    }

    private static int SortIndex(Node expression, SelectStmt original, string?[] names)
    {
        if (RewriteAst.Integer(expression, out int ordinal))
            return ordinal >= 1 && ordinal <= names.Length ? ordinal - 1 : -1;
        if (expression.ColumnRef is { Fields.Count: 1 } c && c.Fields[0].String is { } alias)
        {
            var matches = Enumerable.Range(0, names.Length).Where(i => names[i] == alias.Sval).ToArray();
            if (matches.Length == 1)
                return matches[0];
            if (matches.Length > 1)
                return -1;
        }
        string key = ExpressionSql(expression);
        return original.TargetList.Select((t, i) => (t, i)).Where(x => ExpressionSql(x.t.ResTarget.Val) == key)
            .Select(x => x.i).DefaultIfEmpty(-1).First();
    }
    private static string ExpressionSql(Node node)
    {
        var parsed = RewriteAst.Parse("SELECT 1");
        parsed.Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val = node.Clone();
        return Parser.Deparse(parsed).Value ?? "";
    }
    private static Node Column(int index) => RewriteAst.Parse($"SELECT __spv_ranked.{Quote($"__spv_col_{index}")}").Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val;
    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
}
