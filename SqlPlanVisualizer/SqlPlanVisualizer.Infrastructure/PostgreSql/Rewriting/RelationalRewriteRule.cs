using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Kulcs- és NULL-feltételekre épülő átírások közös, szándékosan szűk bizonyítási kerete.</summary>
public abstract class RelationalRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : PostgreSqlRewriteRule
{
    private readonly IReadOnlyList<DatabaseTableMetadata> _tables = tables?.Distinct().ToArray() ?? Array.Empty<DatabaseTableMetadata>();
    protected abstract string RuleId { get; }
    protected abstract string Title { get; }
    protected abstract string Explanation { get; }
    /// <summary>A jelölt SELECT-et a rendelkezésre álló kulcs-, típus- és NULL-adatokkal igazolva módosítja.</summary>
    protected abstract bool Rewrite(SelectStmt select);
    protected virtual bool Supports(SelectStmt select) => Simple(select);
    public static bool IsRelationalRule(string id) => RuleCatalog.Classify(id)?.RequiresRelationalMetadata == true;

    public override RewriteOutput Output => RewriteOutput.Automatic;

    /// <summary>Minden támogatott SELECT-szinthez külön javaslatot készít a feloldott táblanevek és friss metaadatigény megtartásával.</summary>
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
        var scopes = CandidateScopes(parsed);
        for (int i = 0; i < scopes.Count; i++)
        {
            var candidate = parsed.Clone();
            var select = CandidateScopes(candidate)[i];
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
                IsAlternative = Output == RewriteOutput.Alternative,
                Preconditions = "A javaslat az azonosított táblák aktuális kulcs-, típus- és NULL-adataira épül. Futás előtt ezeket újra ellenőrizzük. " +
                    "Csak egyértelműen feloldott, közvetlen táblákat és egyszerű oszlophivatkozásokat támogatunk; öröklődést, partíciókat és sorbiztonsági szabályokat nem. " +
                    "Az eredmények sorrendje ORDER BY nélkül nem garantált; LIMIT/OFFSET esetén a kiválasztott sorok is eltérhetnek teljes rendezés nélkül. A gyorsulást külön méréssel ellenőrizd."
            });
        }
        return result;
    }

    protected virtual List<SelectStmt> CandidateScopes(ParseResult parsed) => RewriteAst.QueryScopes(parsed);

    /// <summary>A névfeloldás igazolt eredményével sémaminősíti a fizikai táblákat; a CTE-neveket nem kezeli táblaként.</summary>
    private void ResolveTableNames(ParseResult parsed)
    {
        foreach (var table in SqlTableReferences.Read(parsed))
        {
            var relation = table.Node;
            if (table.IsCte || !string.IsNullOrEmpty(relation.Schemaname) ||
                !string.IsNullOrEmpty(relation.Catalogname))
                continue;
            var reference = new DatabaseTableReference(null, relation.Relname);
            var matches = _tables.Where(t => t.ResolvedReferences.Contains(reference)).ToArray();
            if (matches.Length == 1)
                // A rögzített séma a javaslat része: eltérő friss feloldásnál az előellenőrzés elutasítja.
                relation.Schemaname = matches[0].Schema;
        }
    }

    public static IReadOnlyList<DatabaseTableReference> TableReferences(string sql) =>
        SqlTableReferences.PhysicalTables(RewriteAst.Parse(sql));

    /// <summary>A közös bizonyítási keretben nem kezelt csoportosítást, rendezést, lapozást és zárolást kizárja.</summary>
    protected static bool Simple(SelectStmt query) => query.Op == SetOperation.SetopNone && query.IntoClause is null &&
        query.LockingClause.Count == 0 && query.GroupClause.Count == 0 && query.HavingClause is null && query.WindowClause.Count == 0 &&
        query.SortClause.Count == 0 && query.LimitCount is null && query.LimitOffset is null && query.ValuesLists.Count == 0 && query.FromClause.Count == 1;
    protected static bool PlainDistinct(SelectStmt query) => query.DistinctClause.Count == 1 && query.DistinctClause[0].NodeCase == Node.NodeOneofCase.None;

    /// <summary>Csak egyértelmű fizikai táblát fogad el; nézet, partíciós szülő, leszármazottak vagy RLS esetén nincs bizonyítás.</summary>
    protected DatabaseTableMetadata? Table(RangeVar? relation)
    {
        if (relation is null || string.IsNullOrEmpty(relation.Schemaname) || !string.IsNullOrEmpty(relation.Catalogname) ||
            relation.Alias?.Colnames.Count > 0)
            return null;
        var matches = _tables.Where(t => t.Schema == relation.Schemaname && t.Table == relation.Relname).ToArray();
        return matches.Length == 1 && matches[0] is { RelationKind: "r", HasDescendants: false, RowSecurity: false } ? matches[0] : null;
    }

    protected static string Qualifier(RangeVar relation) => relation.Alias?.Aliasname ?? relation.Relname;
    protected static Node QualifiedColumn(RangeVar relation, string column) => PgAst.Column(Qualifier(relation), column).AsNode();

    /// <summary>Egy közvetlen oszlophivatkozást az adott tábla aliasához és katalógusoszlopához köt.</summary>
    protected static ColumnAnalysisMetadata? Column(Node? node, RangeVar relation, DatabaseTableMetadata table, bool unqualified = true)
    {
        if (!RewriteAst.IsColumnReference(node))
            return null;
        var parts = node!.ColumnRef.Fields.Select(f => f.String.Sval).ToArray();
        bool matches = parts.Length == 1 && unqualified ||
            parts.Length == 2 && parts[0] == Qualifier(relation) ||
            parts.Length == 3 && relation.Alias is null && parts[0] == relation.Schemaname && parts[1] == relation.Relname;
        return matches ? table.Columns.SingleOrDefault(column => column.Name == parts[^1] && column.Generated is "" or "s") : null;
    }
    /// <summary>Kizárja a jobb oldalra vagy ismeretlen kiértékelésű kifejezésre támaszkodó szűrést/kimenetet.</summary>
    protected static bool OnlyLeft(Node? node, RangeVar relation, DatabaseTableMetadata table)
    {
        if (node is null)
            return true;
        return !RewriteAst.Contains(node, n => n is FuncCall or SubLink or TypeCast ||
            n is ColumnRef column && Column(new Node { ColumnRef = column }, relation, table, false) is null);
    }
    protected static bool NumericColumn(ColumnAnalysisMetadata? column) => column is { TypeSchema: "pg_catalog", IsDomain: false, TypeName: "int2" or "int4" or "int8" or "numeric" };

    protected static bool KeyType(ColumnAnalysisMetadata? column) => column is { TypeSchema: "pg_catalog", IsDomain: false } && column.TypeName is "int2" or "int4" or "int8" or "uuid";
    protected static bool SameEqualityType(ColumnAnalysisMetadata? leftColumn, ColumnAnalysisMetadata? rightColumn) => KeyType(leftColumn) && KeyType(rightColumn) && leftColumn!.TypeName == rightColumn!.TypeName;
    /// <summary>Ellenőrzi, hogy a kimenet csak az adott tábla támogatott beépített típusú oszlopait tartalmazza.</summary>
    protected static bool Projection(SelectStmt query, RangeVar relation, DatabaseTableMetadata table) => query.TargetList.Count > 0 && query.TargetList.All(target =>
        target.ResTarget is { } t && t.Indirection.Count == 0 && Column(t.Val, relation, table) is { TypeSchema: "pg_catalog", IsDomain: false } column &&
        column.TypeName is "int2" or "int4" or "int8" or "uuid" or "text" or "varchar" or "bpchar" or "bool" or "numeric" or "date" or "timestamp" or "timestamptz");

    /// <summary>A kimeneti oszlopok között teljes, igazolt elsődleges kulcsot keres.</summary>
    protected static bool UniqueProjection(SelectStmt query, RangeVar relation, DatabaseTableMetadata table)
    {
        if (!Projection(query, relation, table))
            return false;
        var projected = query.TargetList.Select(n => Column(n.ResTarget.Val, relation, table)!.Name).ToHashSet();
        return table.Keys.Any(key => IsProjectedPrimaryKey(key, projected, table));
    }

    /// <summary>A kulcs csak azonnal érvényesített, validált és nem NULL elemekkel bizonyít egyediséget.</summary>
    private static bool IsProjectedPrimaryKey(DatabaseKeyMetadata key, HashSet<string> projected, DatabaseTableMetadata table)
    {
        if (key.Kind != "p" || !key.Validated || key.Deferrable || key.Columns.Count == 0) return false;
        if (!key.Columns.All(name => projected.Contains(name) && table.Columns.Any(column =>
            column.Name == name && KeyType(column) && column.IsNullable == false))) return false;
        return table.Indexes.Any(index => IsPrimaryKeyIndex(index, key));
    }

    /// <summary>A kulcshoz használható, nem részleges és alapértelmezett operátorosztályú B-tree indexet követel.</summary>
    private static bool IsPrimaryKeyIndex(DatabaseIndexMetadata index, DatabaseKeyMetadata key) =>
        index.Name == key.IndexName && index.IsPrimary && index.IsUnique && index.IsUsable && index.Method == "btree" &&
        index.HasDefaultOperatorClasses && index.Predicate is null &&
        index.Elements.Where(element => !element.Included).OrderBy(element => element.Position)
            .Select(element => element.Column).SequenceEqual(key.Columns);

    /// <summary>A támogatott, közvetlen két táblás JOIN-t és kizárólag bal oldali kimenetét oldja fel.</summary>
    protected bool Join(SelectStmt query, JoinType kind, out JoinExpr join, out RangeVar left, out RangeVar right,
        out DatabaseTableMetadata leftTable, out DatabaseTableMetadata rightTable)
    {
        join = query.FromClause[0].JoinExpr!;
        left = null!;
        right = null!;
        leftTable = null!;
        rightTable = null!;
        if (join is null || join.Jointype != kind || join.IsNatural || join.Alias is not null || join.UsingClause.Count != 0 ||
            join.Larg?.RangeVar is not { } l || join.Rarg?.RangeVar is not { } r || Table(l) is not { } lt || Table(r) is not { } rt ||
            Qualifier(l) == Qualifier(r) || !EqualityColumns(join.Quals, l, r, lt, rt, out _))
            return false;
        left = l;
        right = r;
        leftTable = lt;
        rightTable = rt;
        return Projection(query, left, leftTable) && query.TargetList.All(t => OnlyLeft(t.ResTarget.Val, l, lt));
    }

    /// <summary>Az ON/WHERE AND-tagjaiból azonos támogatott típusú bal–jobb oszloppárokat gyűjt.</summary>
    protected static bool EqualityColumns(Node? predicate, RangeVar left, RangeVar right,
        DatabaseTableMetadata lt, DatabaseTableMetadata rt, out List<(string Left, string Right)> pairs)
    {
        pairs = [];
        foreach (var node in RewriteAst.Conjuncts(predicate))
        {
            if (node.AExpr is not { } e || RewriteAst.Op(e) != "=") return false;
            var leftColumn = Column(e.Lexpr, left, lt, false);
            var rightColumn = Column(e.Rexpr, right, rt, false);
            if (leftColumn is null || rightColumn is null)
            {
                leftColumn = Column(e.Rexpr, left, lt, false);
                rightColumn = Column(e.Lexpr, right, rt, false);
            }
            if (!SameEqualityType(leftColumn, rightColumn)) return false;
            pairs.Add((leftColumn!.Name, rightColumn!.Name));
        }
        return pairs.Count > 0;
    }

    /// <summary>A megadott táblán és korrelált szűrésen SELECT 1-es EXISTS/NOT EXISTS kifejezést épít.</summary>
    protected static Node Exists(RangeVar relation, Node predicate, bool negated)
    {
        var query = PgAst.Select([PgAst.Const(1)], relation.Clone(), predicate.Clone());
        var exists = new Node { SubLink = new SubLink { SubLinkType = SubLinkType.ExistsSublink, Subselect = new Node { SelectStmt = query } } };
        if (!negated)
            return exists;
        return PgAst.Not(exists).AsNode();
    }
    /// <summary>A külső FROM-ban a bal táblát tartja meg, a jobb oldalt létezésvizsgálatba helyezi.</summary>
    protected static Node ReplaceJoin(SelectStmt query, RangeVar left, RangeVar right, Node predicate, bool negated)
    {
        query.FromClause.Clear();
        query.FromClause.Add(new Node { RangeVar = left.Clone() });
        return query.WhereClause = Exists(right, predicate, negated);
    }
}
