using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Csak bizonyított egyediség és egymást kizáró ágak mellett ajánl UNION ALL-t.</summary>
public sealed class UnionAllRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    public const string Id = "DISJOINT_UNION_ALL_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Bizonyítottan különböző sorok összefűzése UNION ALL-lal";
    protected override string Explanation => "Mindkét ág ugyanannak a táblának a teljes elsődleges kulcsát adja vissza. Egy kimeneti egész oszlopra eltérő egyenlőségfeltételek szűrnek, ezért sem az ágakon belül, sem közöttük nem lehet azonos eredménysor.";
    protected override List<SelectStmt> CandidateScopes(ParseResult parsed) => RewriteAst.QueryScopes(parsed).Count == 0
        ? [] : parsed.Descendants<SelectStmt>().Where(s => s.Op == SetOperation.SetopUnion).ToList();
    protected override bool Supports(SelectStmt s) => s.Op == SetOperation.SetopUnion && !s.All && s.WithClause is null;
    /// <summary>A teljes kulcsot és az eltérő szűrőkonstansokat ellenőrzi, mielőtt elhagyná az ágak közös duplikációszűrését.</summary>
    protected override bool Rewrite(SelectStmt s)
    {
        if (s.Larg is not { } a || s.Rarg is not { } b || !Simple(a) || !Simple(b) || a.WithClause is not null || b.WithClause is not null ||
            a.DistinctClause.Count > 0 || b.DistinctClause.Count > 0 || a.FromClause[0].RangeVar is not { } ar || b.FromClause[0].RangeVar is not { } br ||
            Table(ar) is not { } at || Table(br) is not { } bt || at.Schema != bt.Schema || at.Table != bt.Table ||
            !UniqueProjection(a, ar, at) || !UniqueProjection(b, br, bt) || a.TargetList.Count != b.TargetList.Count) return false;
        var names = a.TargetList.Select(t => Column(t.ResTarget.Val, ar, at)!.Name).ToArray();
        if (!names.SequenceEqual(b.TargetList.Select(t => Column(t.ResTarget.Val, br, bt)!.Name))) return false;
        if (a.WhereClause?.AExpr is not { } x || b.WhereClause?.AExpr is not { } y || RewriteAst.Op(x) != "=" || RewriteAst.Op(y) != "=" ||
            Column(x.Lexpr, ar, at) is not { TypeName: "int2" or "int4" or "int8" } ac ||
            Column(y.Lexpr, br, bt) is not { } bc || ac.Name != bc.Name || !names.Contains(ac.Name) || !SameEqualityType(ac, bc) ||
            !RewriteAst.Integer(x.Rexpr, out int av) || !RewriteAst.Integer(y.Rexpr, out int bv) || av == bv) return false;
        s.All = true;
        return true;
    }
}
