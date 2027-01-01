using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A darabszám helyett csak létezést vizsgáló feltételhez épít EXISTS allekérdezést.</summary>
public sealed class CountExistenceRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "COUNT_EXISTENCE_REWRITE";
    protected override string Title => "Darabszám helyett létezésvizsgálat";
    protected override string Explanation => "A COUNT összehasonlítása csak a megfelelő sor létezését vizsgálta. EXISTS vagy NOT EXISTS alakot készítettünk, a korrelált szűrés megtartásával.";
    protected override string Preconditions => "Közvetlen táblákból és JOIN-okból álló COUNT(*) vagy minősített belső oszlopot számoló COUNT allekérdezés; nincs GROUP BY, HAVING, LIMIT, OFFSET vagy függvényes szűrés. A szűrés kiértékelése ne okozzon hibát vagy mellékhatást: az EXISTS korábban leállhat.";
    /// <summary>A COUNT(oszlop) NULL-kizárását külön szűrőben őrzi meg, majd SELECT 1-es EXISTS-t készít.</summary>
    protected override Node? Rewrite(Node predicate)
    {
        if (predicate.AExpr is not { } expression || !CountExistencePattern.TryRead(expression, out var select, out bool negate))
            return null;
        var query = select.Clone();
        var count = query.TargetList[0].ResTarget.Val.FuncCall;
        if (!count.AggStar)
        {
            // IS NOT NULL összetett értéknél mezőket is vizsgálna; a COUNT az egész érték NULL-voltát nézi.
            var present = RewriteAst.Parse("SELECT x IS DISTINCT FROM NULL").Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val;
            present.AExpr.Lexpr = count.Args[0].Clone();
            query.WhereClause = query.WhereClause is null ? present : PgAst.And(query.WhereClause, present).AsNode();
        }
        query.TargetList.Clear();
        query.TargetList.Add(PgAst.Target(PgAst.Const(1)).AsNode());
        var exists = new Node { SubLink = new SubLink { SubLinkType = SubLinkType.ExistsSublink, Subselect = new Node { SelectStmt = query } } };
        if (!negate)
            return exists;
        return PgAst.Not(exists).AsNode();
    }
}
