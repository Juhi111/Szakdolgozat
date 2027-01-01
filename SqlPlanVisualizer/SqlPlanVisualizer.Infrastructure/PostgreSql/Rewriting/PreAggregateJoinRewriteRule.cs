using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A jobb oldali összesítést a kapcsolás elé helyező, külön mérendő alternatíva.</summary>
public sealed class PreAggregateJoinRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : AggregateJoinRewriteRule(tables)
{
    public const string Id = "PREAGGREGATE_JOIN_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Összesítés az összekapcsolás előtt – mérhető alternatíva";
    protected override string Explanation => "A jobb tábla találatait előbb kapcsolási kulcsonként összesítjük, majd az egyedi bal oldali sorhoz kapcsoljuk. Az EXISTS kizárja a pár nélküli jobb sorokat az összesítésből is. Ez többletbeolvasással járhat, ezért külön mérjük.";
    protected override bool Supports(SelectStmt s) => s.Op == SetOperation.SetopNone && s.FromClause.Count == 1 && s.WithClause is null &&
        s.DistinctClause.Count == 0 && s.GroupClause.Count > 0 && s.HavingClause is null && s.WhereClause is null &&
        s.WindowClause.Count == 0 && s.SortClause.Count == 0 && s.LimitCount is null && s.LimitOffset is null;
    /// <summary>Kulcsokkal igazolja, hogy a gyermekenkénti csoportosítás után a külső GROUP BY elhagyható.</summary>
    protected override bool Rewrite(SelectStmt s)
    {
        if (s.FromClause[0].JoinExpr is not { Jointype: JoinType.JoinInner, Alias: null, IsNatural: false, UsingClause.Count: 0 } join ||
            join.Larg.RangeVar is not { } parent || join.Rarg.RangeVar is not { } child || Qualifier(parent) == Qualifier(child) ||
            Table(parent) is not { } pt || Table(child) is not { } ct || !EqualityColumns(join.Quals, parent, child, pt, ct, out var pairs) ||
            s.GroupClause.Any(g => Column(g, parent, pt, false) is null)) return false;
        // A kapcsolás és a csoportosítás is teljes bal kulcsra épül: egy gyermekcsoporthoz egy szülősor tartozik.
        var proof = new SelectStmt();
        proof.TargetList.Add(pairs.Select(p => Target(QualifiedColumn(parent, p.Left), "")));
        if (!UniqueProjection(proof, parent, pt)) return false;
        proof.TargetList.Clear();
        proof.TargetList.Add(s.GroupClause.Select(g => Target(g.Clone(), "")));
        if (!UniqueProjection(proof, parent, pt) || !s.TargetList.Any(t => Aggregate(t.ResTarget?.Val, child, ct))) return false;
        var names = SqlOutputColumns.Read(s).Select(c => c.Name).ToArray();
        if (names.Any(n => n is null) || s.TargetList.Any(t => t.ResTarget is not { } r ||
            !(Column(r.Val, parent, pt, false) is not null || Aggregate(r.Val, child, ct)))) return false;
        string alias = FreshAlias(s);
        var grouped = Grouped(child, pairs);
        // A pár nélküli gyermekek az eredeti INNER JOIN-ban sem jutnának el az aggregálásig.
        grouped.WhereClause = Exists(parent, join.Quals, false);
        for (int i = 0; i < s.TargetList.Count; i++)
        {
            var target = s.TargetList[i].ResTarget;
            if (!Aggregate(target.Val, child, ct)) continue;
            string output = "__value_" + i;
            grouped.TargetList.Add(Target(target.Val.Clone(), output));
            target.Val = PgAst.Column(alias, output).AsNode();
            target.Name = names[i]!;
        }
        join.Rarg = Derived(grouped, alias);
        join.Quals = GroupJoin(parent, pairs, alias);
        s.GroupClause.Clear();
        return true;
    }
}
