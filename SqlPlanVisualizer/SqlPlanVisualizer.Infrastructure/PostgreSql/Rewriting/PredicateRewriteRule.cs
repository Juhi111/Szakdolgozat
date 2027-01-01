using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Egy SELECT saját WHERE/HAVING/ON feltételét cserél egy klónozott AST-ben.</summary>
public abstract class PredicateRewriteRule : PostgreSqlRewriteRule
{
    protected abstract string RuleId { get; }
    protected abstract string Title { get; }
    protected abstract string Explanation { get; }
    protected abstract string Preconditions { get; }
    /// <summary>A jelölt feltétel helyettesítőjét adja, vagy null-t, ha az alak nem biztonságosan támogatott.</summary>
    protected abstract Node? Rewrite(Node predicate);
    protected virtual Node PredicateForRewrite(Node predicate) => predicate;
    protected virtual bool IncludeNegatedPredicates => true;

    public override RewriteOutput Output => RewriteOutput.Automatic;

    public override IEnumerable<SqlRewriteSuggestion> Suggest(string sql) => Candidates(sql, ReadInput(sql));

    /// <summary>SELECT-szintenként és feltételenként külön AST-másolaton próbál átírást, majd visszaparzolja a generált SQL-t.</summary>
    private IEnumerable<SqlRewriteSuggestion> Candidates(string sql, ParseResult parsed)
    {
        if (parsed.Stmts.Count != 1 || parsed.Stmts[0].Stmt.SelectStmt is null)
            yield break;
        var scopes = RewriteAst.QueryScopes(parsed);
        for (int scopeIndex = 0; scopeIndex < scopes.Count; scopeIndex++)
        {
            var predicates = RewriteAst.Predicates(scopes[scopeIndex], IncludeNegatedPredicates);
            for (int i = 0; i < predicates.Count; i++)
            {
                // A sikertelen próbákhoz csak a feltételt másoljuk. A szabály esetleges módosítása így sem érinti a többi jelöltet.
                var predicate = PredicateForRewrite(predicates[i].Clone());
                var requirement = RewriteColumnResolver.Resolve(RuleId, scopes[scopeIndex], predicate, parsed);
                if (RewriteColumnResolver.RequiresTypeCheck(RuleId) && requirement is null)
                    continue;
                var replacement = Rewrite(predicate);
                if (replacement is null)
                    continue;
                // Az azonos bejárási sorrend a teljes másolatban is ugyanazt a SELECT-et és feltételt jelöli ki.
                var candidate = parsed.Clone();
                var scope = RewriteAst.QueryScopes(candidate)[scopeIndex];
                var slot = RewriteAst.Predicates(scope, IncludeNegatedPredicates)[i];
                candidate.Rewrite(visit => ReferenceEquals(visit.Node, slot.Unwrap()) ? NodeEdit.ReplaceWith(replacement) : NodeEdit.Keep);
                var deparsed = Parser.Deparse(candidate);
                if (deparsed.Error is not null || string.IsNullOrWhiteSpace(deparsed.Value))
                    continue;
                RewriteAst.Parse(deparsed.Value);
                yield return new SqlRewriteSuggestion
                {
                    MetadataRequirement = requirement,
                    RuleId = RuleId,
                    Title = Title,
                    OriginalSql = sql,
                    SuggestedSql = deparsed.Value,
                    Explanation = Explanation + " Ez a lépés egy feltételt módosít. Az AST-ből generált SQL formázása változhat, megjegyzései kimaradnak.",
                    Preconditions = Preconditions + " A beépített típusokat és operátorokat feltételezzük. " +
                        "Az alkalmazási feltételek önmagukban nem bizonyítanak eredményegyezést vagy gyorsulást; ezekről a külön ellenőrzés és mérés ad visszajelzést."
                };
            }
        }
    }
}
