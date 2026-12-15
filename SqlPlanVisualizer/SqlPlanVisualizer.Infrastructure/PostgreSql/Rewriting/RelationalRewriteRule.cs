using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Kulcs- és NULL-feltételekre épülő átírások közös, szándékosan szűk bizonyítási kerete.</summary>
public abstract class RelationalRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : PostgreSqlRewriteRule
{
    private readonly IReadOnlyList<DatabaseTableMetadata> _tables = tables?.Distinct().ToArray() ?? Array.Empty<DatabaseTableMetadata>();
    protected abstract string RuleId
    {
        get;
    }
    protected abstract string Title
    {
        get;
    }
    protected abstract string Explanation
    {
        get;
    }
    protected abstract bool Rewrite(SelectStmt select);
    protected virtual bool Supports(SelectStmt select) => Simple(select);
    public static bool IsRelationalRule(string id) => RuleCatalog.Classify(id)?.RequiresRelationalMetadata == true;

    public override RewriteOutput Output => RewriteOutput.Automatic;

    public override IReadOnlyList<SqlRewriteSuggestion> Suggest(string sql)
    {
        if (_tables.Count == 0)
            return Array.Empty<SqlRewriteSuggestion>();
        ParseResult parsed;
        try
        {
            parsed = ReadInput(sql).Clone();
        }
        catch (FormatException) { return Array.Empty<SqlRewriteSuggestion>(); }
        if (parsed.Stmts.Count != 1 || parsed.Stmts[0].Stmt.SelectStmt is null)
            return Array.Empty<SqlRewriteSuggestion>();
        ResolveTableNames(parsed);
        var result = new List<SqlRewriteSuggestion>();
        var scopes = RewriteAst.QueryScopes(parsed);
        for (int i = 0; i < scopes.Count; i++)
        {
            var candidate = parsed.Clone();
            var select = RewriteAst.QueryScopes(candidate)[i];
            if (!Supports(select) || !Rewrite(select))
                continue;
            var output = Parser.Deparse(candidate);
            if (output.Error is not null || string.IsNullOrWhiteSpace(output.Value))
                continue;
            try
            {
                RewriteAst.Parse(output.Value);
            }
            catch (FormatException) { continue; }
            result.Add(new SqlRewriteSuggestion
            {
                RuleId = RuleId,
                Title = Title,
                OriginalSql = sql,
                SuggestedSql = output.Value,
                Explanation = Explanation,
                RequiresRelationalMetadata = true,
                Preconditions = "A javaslat az azonosított táblák aktuális kulcs-, típus- és NULL-adataira épül. Futás előtt ezeket újra ellenőrizzük. " +
                    "Csak egyértelműen feloldott, közvetlen táblákat és egyszerű oszlophivatkozásokat támogatunk; öröklődést, partíciókat és sorbiztonsági szabályokat nem. " +
                    "Az eredmények sorrendje ORDER BY nélkül nem garantált; LIMIT/OFFSET esetén a kiválasztott sorok is eltérhetnek teljes rendezés nélkül. A gyorsulást külön méréssel ellenőrizd."
            });
        }
        return result;
    }

    private void ResolveTableNames(ParseResult parsed)
    {
        var ctes = RewriteAst.CteNames(parsed);
        new PostgreSqlAstWalker().Walk(parsed, 1, entry =>
        {
            if (entry.Node is not RangeVar relation || !string.IsNullOrEmpty(relation.Schemaname) ||
                !string.IsNullOrEmpty(relation.Catalogname) || ctes.Contains(relation.Relname))
                return;
            var reference = new DatabaseTableReference(null, relation.Relname);
            var matches = _tables.Where(t => t.ResolvedReferences.Contains(reference)).ToArray();
            if (matches.Length == 1)
                // A rögzített séma a javaslat része: eltérő friss feloldásnál az előellenőrzés elutasítja.
                relation.Schemaname = matches[0].Schema;
        });
    }

    public static IReadOnlyList<DatabaseTableReference> TableReferences(string sql)
    {
        var parsed = RewriteAst.Parse(sql);
        var references = new HashSet<DatabaseTableReference>();
        var ctes = RewriteAst.CteNames(parsed);
        // A sémával megadott név nem hivatkozhat CTE-re, és nem függ a search_path feloldásától.
        new PostgreSqlAstWalker().Walk(parsed, 1, entry =>
        {
            if (entry.Node is RangeVar relation && string.IsNullOrEmpty(relation.Catalogname) &&
                (!string.IsNullOrEmpty(relation.Schemaname) || !ctes.Contains(relation.Relname)))
                references.Add(new(string.IsNullOrEmpty(relation.Schemaname) ? null : relation.Schemaname, relation.Relname));
        });
        return references.ToArray();
    }

    protected static bool Simple(SelectStmt s) => s.Op == SetOperation.SetopNone && s.IntoClause is null &&
        s.LockingClause.Count == 0 && s.GroupClause.Count == 0 && s.HavingClause is null && s.WindowClause.Count == 0 &&
        s.SortClause.Count == 0 && s.LimitCount is null && s.LimitOffset is null && s.ValuesLists.Count == 0 && s.FromClause.Count == 1;
    protected static bool PlainDistinct(SelectStmt s) => s.DistinctClause.Count == 1 && s.DistinctClause[0].NodeCase == Node.NodeOneofCase.None;

    protected DatabaseTableMetadata? Table(RangeVar? relation)
    {
        if (relation is null || string.IsNullOrEmpty(relation.Schemaname) || !string.IsNullOrEmpty(relation.Catalogname) ||
            relation.Alias?.Colnames.Count > 0)
            return null;
        var matches = _tables.Where(t => t.Schema == relation.Schemaname && t.Table == relation.Relname).ToArray();
        return matches.Length == 1 && matches[0] is { RelationKind: "r", HasDescendants: false, RowSecurity: false } ? matches[0] : null;
    }

    protected static string Qualifier(RangeVar relation) => relation.Alias?.Aliasname ?? relation.Relname;
    protected static Node QualifiedColumn(RangeVar relation, string column) => RewriteAst.Parse(
        "SELECT " + Quote(Qualifier(relation)) + "." + Quote(column)).Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val;
    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
    protected static ColumnAnalysisMetadata? Column(Node? node, RangeVar relation, DatabaseTableMetadata table, bool unqualified = true)
    {
        if (!RewriteAst.Column(node))
            return null;
        var parts = node!.ColumnRef.Fields.Select(f => f.String.Sval).ToArray();
        bool matches = parts.Length == 1 && unqualified ||
            parts.Length == 2 && parts[0] == Qualifier(relation) ||
            parts.Length == 3 && relation.Alias is null && parts[0] == relation.Schemaname && parts[1] == relation.Relname;
        return matches ? table.Columns.SingleOrDefault(c => c.Name == parts[^1] && c.Generated is "" or "s") : null;
    }
    protected static bool OnlyLeft(Node? node, RangeVar relation, DatabaseTableMetadata table)
    {
        if (node is null)
            return true;
        return !RewriteAst.Contains(node, n => n is FuncCall or SubLink or TypeCast ||
            n is ColumnRef c && Column(new Node { ColumnRef = c }, relation, table, false) is null);
    }
    protected static bool KeyType(ColumnAnalysisMetadata? c) => c is { TypeSchema: "pg_catalog", IsDomain: false } && c.TypeName is "int2" or "int4" or "int8" or "uuid";
    protected static bool SameEqualityType(ColumnAnalysisMetadata? a, ColumnAnalysisMetadata? b) => KeyType(a) && KeyType(b) && a!.TypeName == b!.TypeName;
    protected static bool Projection(SelectStmt s, RangeVar relation, DatabaseTableMetadata table) => s.TargetList.Count > 0 && s.TargetList.All(target =>
        target.ResTarget is { } t && t.Indirection.Count == 0 && Column(t.Val, relation, table) is { TypeSchema: "pg_catalog", IsDomain: false } c &&
        c.TypeName is "int2" or "int4" or "int8" or "uuid" or "text" or "varchar" or "bpchar" or "bool" or "numeric" or "date" or "timestamp" or "timestamptz");

    protected static bool UniqueProjection(SelectStmt s, RangeVar relation, DatabaseTableMetadata table)
    {
        if (!Projection(s, relation, table))
            return false;
        var projected = s.TargetList.Select(n => Column(n.ResTarget.Val, relation, table)!.Name).ToHashSet();
        return table.Keys.Any(key => key.Kind == "p" && key.Validated && !key.Deferrable && key.Columns.Count > 0 &&
            key.Columns.All(name => projected.Contains(name) && table.Columns.Any(c => c.Name == name && KeyType(c) && c.IsNullable == false)) &&
            table.Indexes.Any(i => i.Name == key.IndexName && i.IsPrimary && i.IsUnique && i.IsUsable && i.Method == "btree" &&
                i.HasDefaultOperatorClasses && i.Predicate is null &&
                i.Elements.Where(e => !e.Included).OrderBy(e => e.Position).Select(e => e.Column).SequenceEqual(key.Columns)));
    }

    protected bool Join(SelectStmt s, JoinType kind, out JoinExpr join, out RangeVar left, out RangeVar right,
        out DatabaseTableMetadata leftTable, out DatabaseTableMetadata rightTable)
    {
        join = s.FromClause[0].JoinExpr!;
        left = null!;
        right = null!;
        leftTable = null!;
        rightTable = null!;
        if (join is null || join.Jointype != kind || join.IsNatural || join.Alias is not null || join.UsingClause.Count != 0 ||
            join.Larg?.RangeVar is not { } l || join.Rarg?.RangeVar is not { } r || Table(l) is not { } lt || Table(r) is not { } rt ||
            Qualifier(l) == Qualifier(r) || join.Quals?.AExpr is not { } predicate || RewriteAst.Op(predicate) != "=")
            return false;
        var a = Column(predicate.Lexpr, l, lt, false);
        var b = Column(predicate.Rexpr, r, rt, false);
        if (a is null || b is null)
        {
            a = Column(predicate.Rexpr, l, lt, false);
            b = Column(predicate.Lexpr, r, rt, false);
        }
        if (!SameEqualityType(a, b))
            return false;
        left = l;
        right = r;
        leftTable = lt;
        rightTable = rt;
        return Projection(s, left, leftTable) && s.TargetList.All(t => OnlyLeft(t.ResTarget.Val, l, lt));
    }

    protected static Node Exists(RangeVar relation, Node predicate, bool negated)
    {
        var query = RewriteAst.Parse("SELECT 1").Stmts[0].Stmt.SelectStmt;
        query.FromClause.Add(new Node { RangeVar = relation.Clone() });
        query.WhereClause = predicate.Clone();
        var exists = new Node { SubLink = new SubLink { SubLinkType = SubLinkType.ExistsSublink, Subselect = new Node { SelectStmt = query } } };
        if (!negated)
            return exists;
        var not = new BoolExpr { Boolop = BoolExprType.NotExpr };
        not.Args.Add(exists);
        return new Node { BoolExpr = not };
    }
    protected static Node ReplaceJoin(SelectStmt s, RangeVar left, RangeVar right, Node predicate, bool negated)
    {
        s.FromClause.Clear();
        s.FromClause.Add(new Node { RangeVar = left.Clone() });
        return s.WhereClause = Exists(right, predicate, negated);
    }
}
