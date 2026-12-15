using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Egy SELECT saját WHERE/ON feltételét cserél egy klónozott AST-ben.</summary>
public abstract class PredicateRewriteRule : PostgreSqlRewriteRule
{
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
    protected abstract string Preconditions
    {
        get;
    }
    protected abstract Node? Rewrite(Node predicate);
    protected virtual Node PredicateForRewrite(Node predicate) => predicate;
    protected virtual bool IncludeNegatedPredicates => true;

    public override RewriteOutput Output => RewriteOutput.Automatic;

    public override IReadOnlyList<SqlRewriteSuggestion> Suggest(string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        var parsed = ReadInput(sql);
        if (parsed.Stmts.Count != 1 || parsed.Stmts[0].Stmt.SelectStmt is null)
            return Array.Empty<SqlRewriteSuggestion>();
        var suggestions = new List<SqlRewriteSuggestion>();
        var scopes = RewriteAst.QueryScopes(parsed);
        for (int scopeIndex = 0; scopeIndex < scopes.Count; scopeIndex++)
        {
            var predicates = RewriteAst.PredicateSlots(scopes[scopeIndex], IncludeNegatedPredicates);
            for (int i = 0; i < predicates.Count; i++)
            {
                // A sikertelen próbákhoz csak a feltételt másoljuk. A szabály esetleges módosítása így sem érinti a többi jelöltet.
                var predicate = PredicateForRewrite(predicates[i].Node.Clone());
                var requirement = RewriteColumnResolver.Resolve(RuleId, scopes[scopeIndex], predicate, parsed);
                if (RewriteColumnResolver.RequiresTypeCheck(RuleId) && requirement is null)
                    continue;
                var replacement = Rewrite(predicate);
                if (replacement is null)
                    continue;
                var candidate = parsed.Clone();
                var scope = RewriteAst.QueryScopes(candidate)[scopeIndex];
                var slot = RewriteAst.PredicateSlots(scope, IncludeNegatedPredicates)[i];
                slot.Replace(replacement);
                var deparsed = Parser.Deparse(candidate);
                if (deparsed.Error is not null || string.IsNullOrWhiteSpace(deparsed.Value))
                    continue;
                RewriteAst.Parse(deparsed.Value);
                suggestions.Add(new SqlRewriteSuggestion
                {
                    MetadataRequirement = requirement,
                    RuleId = RuleId,
                    Title = Title,
                    OriginalSql = sql,
                    SuggestedSql = deparsed.Value,
                    Explanation = Explanation + " Ez a lépés egy feltételt módosít. Az AST-ből generált SQL formázása változhat, megjegyzései kimaradnak.",
                    Preconditions = Preconditions + " A beépített típusokat és operátorokat feltételezzük. " +
                        "Az alkalmazási feltételek önmagukban nem bizonyítanak eredményegyezést vagy gyorsulást; ezekről a külön ellenőrzés és mérés ad visszajelzést."
                });
            }
        }
        return suggestions;
    }
}
