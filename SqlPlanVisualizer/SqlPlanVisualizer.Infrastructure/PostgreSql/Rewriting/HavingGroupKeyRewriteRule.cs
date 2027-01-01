using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A csoportkulcs önálló HAVING feltételét a sorok korábbi WHERE szűrésébe helyezi.</summary>
public sealed class HavingGroupKeyRewriteRule : PostgreSqlRewriteRule
{
    public override RewriteOutput Output => RewriteOutput.Automatic;

    public override IEnumerable<SqlRewriteSuggestion> Suggest(string sql) => Candidates(sql, ReadInput(sql));

    /// <summary>SELECT-szintenként egy csoportkulcs-feltételt mozgat át, a többi HAVING és az eredeti WHERE megőrzésével.</summary>
    private IEnumerable<SqlRewriteSuggestion> Candidates(string sql, ParseResult parsed)
    {
        if (parsed.Stmts.Count != 1 || parsed.Stmts[0].Stmt.SelectStmt is null)
            yield break;
        var scopes = RewriteAst.QueryScopes(parsed);
        for (int scopeIndex = 0; scopeIndex < scopes.Count; scopeIndex++)
        {
            var select = scopes[scopeIndex];
            if (RewriteAst.DirectRelations(select) is null || select.GroupClause.Count == 0 || select.GroupClause.Any(n => !RewriteAst.IsColumnReference(n)) ||
                RewriteAst.Contains(select, n => n is SubLink || n is FuncCall f && RewriteAst.GetFunctionName(f) is not ("count" or "sum" or "min" or "max" or "avg")))
                continue;
            var predicates = RewriteAst.Conjuncts(select.HavingClause);
            for (int i = 0; i < predicates.Count; i++)
            {
                var e = predicates[i].AExpr;
                if (RewriteAst.Op(e) is not ("=" or "<>" or "<" or "<=" or ">" or ">="))
                    continue;
                Node? column = null;
                if (RewriteAst.IsColumnReference(e!.Lexpr) && RewriteAst.Literal(e.Rexpr))
                    column = e.Lexpr;
                else if (RewriteAst.IsColumnReference(e.Rexpr) && RewriteAst.Literal(e.Lexpr))
                    column = e.Rexpr;
                if (column is null || !select.GroupClause.Any(key => RewriteAst.SameColumn(key, column)))
                    continue;
                var clone = parsed.Clone();
                var query = RewriteAst.QueryScopes(clone)[scopeIndex];
                var slots = RewriteAst.Conjuncts(query.HavingClause);
                var moved = slots[i].Clone();
                var remaining = slots.Where((_, index) => index != i).Select(s => s.Clone()).ToList();
                query.HavingClause = remaining.Count == 0 ? null : remaining.Count == 1 ? remaining[0] : PgAst.And(remaining.ToArray()).AsNode();
                query.WhereClause = query.WhereClause is null ? moved : PgAst.And(query.WhereClause, moved).AsNode();
                var deparsed = Parser.Deparse(clone);
                if (deparsed.Error is not null || string.IsNullOrWhiteSpace(deparsed.Value))
                    continue;
                RewriteAst.Parse(deparsed.Value);
                yield return new SqlRewriteSuggestion
                {
                    RuleId = "HAVING_GROUP_KEY_REWRITE",
                    Title = "Csoportosító oszlop szűrése a csoportosítás előtt",
                    OriginalSql = sql,
                    SuggestedSql = deparsed.Value,
                    Explanation = "Egy csoportosító oszlop egész vagy szöveg literállal végzett összehasonlítását áthelyeztük a WHERE részbe. " +
                        "A meglévő WHERE zárójelezett AND kapcsolatot kap, a többi HAVING feltétel megmarad. Az optimalizáló ezt már magától is elvégezheti; gyorsulást nem ígérünk. A formázás változhat, a megjegyzések kimaradnak.",
                    Preconditions = "Csak egyszerű, közvetlen oszlopok szerinti GROUP BY és önálló/AND alatti HAVING. " +
                        "ROLLUP/CUBE/GROUPING SETS és összetett OR nem támogatott. Beépített típusokat és tiszta aggregátumokat feltételezünk. " +
                        "Az aggregálás kihagyása nem fedhet el túlcsordulást vagy más hibát. Az eredményazonosságot és a teljesítményt külön ellenőrizd."
                };
            }
        }
    }
}
