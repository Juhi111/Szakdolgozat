using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Egy oszlop több kizárt konstansértékét gyűjti közös NOT IN feltételbe.</summary>
public sealed class AndToNotInRewriteRule : PredicateRewriteRule
{
    public const string Id = "AND_TO_NOT_IN_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Kizárt értékek összevonása NOT IN-listába";
    protected override string Explanation => "Az AND több ága ugyanannak az oszlopnak egy-egy értékét zárja ki; a többi feltételt megtartjuk. A NOT IN ezt egyetlen felsorolással fejezi ki.";
    protected override string Preconditions => "Azonos közvetlen oszlop és azonos fajtájú, nem NULL egész vagy szövegkonstansok; beépített összehasonlítás. Függvényt, castot, paraméterlistát és eltérő oszlopokat nem vonunk össze.";
    /// <summary>Egy homogén értékcsoportot cserél; az AND többi, más célú feltételét megőrzi.</summary>
    protected override Node? Rewrite(Node predicate)
    {
        if (predicate.BoolExpr is not { Boolop: BoolExprType.AndExpr } conjunction) return null;
        var candidates = new List<(Node Node, Node Column, Node Value)>();
        foreach (var node in conjunction.Args)
            if (ListPredicatePattern.Comparison(node, "<>", out var column, out var value))
                candidates.Add((node, column, value));
        var group = candidates.GroupBy(item => string.Join("\0", item.Column.ColumnRef.Fields.Select(f => f.String.Sval)))
            .FirstOrDefault(g => g.Count() > 1 && RewriteAst.Homogeneous(g.Select(item => item.Value)))?.ToArray();
        if (group is null) return null;
        var result = PgAst.In(group[0].Column.Clone(), group.Select(item => item.Value.Clone()).ToArray()).AsNode();
        result.AExpr.Name[0].String.Sval = "<>";
        var removed = group.Select(item => item.Node).ToHashSet();
        var remaining = conjunction.Args.Where(n => !removed.Contains(n)).Select(n => n.Clone()).Append(result).ToArray();
        return remaining.Length == 1 ? result : PgAst.And(remaining).AsNode();
    }
}
