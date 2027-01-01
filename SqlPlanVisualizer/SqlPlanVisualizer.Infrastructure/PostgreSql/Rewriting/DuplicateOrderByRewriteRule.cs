using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Az ORDER BY-ban ismételt közvetlen oszlophivatkozásokból az elsőt tartja meg.</summary>
public sealed class DuplicateOrderByRewriteRule : StructuralRewriteRule
{
    public const string Id = "DUPLICATE_ORDER_BY_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Ismétlődő rendezési oszlop elhagyása";
    protected override string Explanation => "Ugyanaz a közvetlen oszlop már korábban meghatározta a sorrendet, ezért a későbbi ismétlése elhagyható. Az első rendezési előfordulást tartjuk meg.";
    /// <summary>Az első oszlopelőfordulás rendezi el a sorokat, ezért a későbbi ismétlések már nem számítanak.</summary>
    protected override bool Rewrite(ParseResult parsed)
    {
        bool changed = false;
        foreach (var select in RewriteAst.QueryScopes(parsed))
        {
            var seen = new List<Node>();
            for (int i = 0; i < select.SortClause.Count; i++)
            {
                if (select.SortClause[i].SortBy is not { UseOp.Count: 0 } sort || !RewriteAst.IsColumnReference(sort.Node)) continue;
                if (!seen.Any(n => RewriteAst.SameColumn(n, sort.Node))) { seen.Add(sort.Node); continue; }
                select.SortClause.RemoveAt(i--);
                changed = true;
            }
        }
        return changed;
    }
}
