using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Azonos kapcsolatra számított korrelált aggregátumokat von közös csoportosított JOIN-ba.</summary>
public sealed class ScalarAggregateJoinRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : AggregateJoinRewriteRule(tables)
{
    public const string Id = "SCALAR_AGGREGATE_JOIN_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Korrelált összesítések közös JOIN-ban – mérhető alternatíva";
    protected override string Explanation => "Az azonos kapcsolatra számított összesítések egy csoportosított allekérdezésbe kerülnek. A LEFT JOIN megtartja a találat nélküli külső sorokat is; a COUNT hiányzó találatnál továbbra is bigint típusú 0, a SUM és AVG NULL.";
    private sealed record AggregateSource(int Index, SelectStmt Query, RangeVar Relation, List<(string Left, string Right)> Keys);
    protected override bool Supports(SelectStmt s) => Simple(s) && s.WithClause is null && s.DistinctClause.Count == 0 && s.WhereClause is null;
    /// <summary>Azonos gyermekforrás és kulcspárok aggregátumait csoportosítja, a hiányzó COUNT eredményét 0-ra pótolva.</summary>
    protected override bool Rewrite(SelectStmt s)
    {
        if (s.FromClause[0].RangeVar is not { } parent || Table(parent) is not { } pt) return false;
        var names = SqlOutputColumns.Read(s).Select(c => c.Name).ToArray();
        if (names.Length != s.TargetList.Count || names.Any(n => n is null)) return false;
        var candidates = new List<AggregateSource>();
        foreach (var (target, index) in s.TargetList.Select((t, i) => (t.ResTarget, i)))
        {
            if (target is null) return false;
            if (Column(target.Val, parent, pt, false) is not null) continue;
            if (target.Val.SubLink is not { SubLinkType: SubLinkType.ExprSublink } link || link.Subselect?.SelectStmt is not { } q ||
                !Simple(q) || q.WithClause is not null || q.DistinctClause.Count != 0 || q.TargetList.Count != 1 ||
                q.FromClause[0].RangeVar is not { } child || Qualifier(parent) == Qualifier(child) || Table(child) is not { } ct ||
                !Aggregate(q.TargetList[0].ResTarget?.Val, child, ct) || !EqualityColumns(q.WhereClause, parent, child, pt, ct, out var keys)) return false;
            candidates.Add(new(index, q, child, keys));
        }
        if (candidates.Count == 0) return false;
        // Egy javaslat az azonos forrású és kapcsolású összesítéseket együtt cseréli.
        var first = candidates[0];
        var selected = candidates.Where(c => c.Relation.Schemaname == first.Relation.Schemaname &&
            c.Relation.Relname == first.Relation.Relname && c.Keys.SequenceEqual(first.Keys)).ToArray();
        var relation = first.Relation;
        var pairs = first.Keys;
        string alias = FreshAlias(s);
        var grouped = Grouped(relation, pairs);
        grouped.WhereClause = Exists(parent, first.Query.WhereClause, false);
        foreach (var item in selected)
        {
            string output = "__value_" + item.Index;
            var aggregate = item.Query.TargetList[0].ResTarget.Val.Clone();
            if (aggregate.FuncCall.Args.Count == 1)
                aggregate.FuncCall.Args[0] = QualifiedColumn(relation, aggregate.FuncCall.Args[0].ColumnRef.Fields.Last().String.Sval);
            grouped.TargetList.Add(Target(aggregate, output));
            Node value = PgAst.Column(alias, output).AsNode();
            // A skalár COUNT üres halmazon 0; a csoportosított LEFT JOIN hiányzó sora viszont NULL-t hozna.
            if (RewriteAst.GetFunctionName(aggregate.FuncCall) == "count")
            {
                var coalesce = RewriteAst.Parse("SELECT COALESCE(NULL, 0::pg_catalog.int8)").Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val;
                coalesce.CoalesceExpr.Args[0] = value;
                value = coalesce;
            }
            s.TargetList[item.Index].ResTarget.Val = value;
            s.TargetList[item.Index].ResTarget.Name = names[item.Index]!;
        }
        s.FromClause[0] = new Node
        {
            JoinExpr = new JoinExpr
            {
                Jointype = JoinType.JoinLeft,
                Larg = new Node { RangeVar = parent.Clone() },
                Rarg = Derived(grouped, alias),
                Quals = GroupJoin(parent, pairs, alias)
            }
        };
        return true;
    }
}
