using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class PredicateRewriteIsolationTests
{
    [Fact]
    public void CombinedRewriteBuildsOnlyTheCandidateUsedAtEachStep()
    {
        const string sql = "SELECT id FROM public.a WHERE y = 2 AND z = 2";
        var rule = new MutatingProbeRule();
        var combined = new SqlRewriteService([rule]).SuggestCombined(sql);
        Assert.NotNull(combined);
        Assert.Equal(2, combined.AppliedSteps.Count);
        Assert.Equal(2, rule.SuccessfulRewrites);
        Assert.Contains("y = 3", combined.SuggestedSql);
        Assert.Contains("z = 3", combined.SuggestedSql);
    }

    [Fact]
    public void PartialEnumerationDoesNotLoseCandidatesOrMutateTheInput()
    {
        const string sql = "SELECT id FROM public.a WHERE y = 2 AND z = 2";
        var rule = new MutatingProbeRule();
        var candidates = rule.Suggest(sql);
        Assert.Equal(0, rule.SuccessfulRewrites);
        var first = candidates.First();
        Assert.Equal(1, rule.SuccessfulRewrites);
        var all = candidates.ToArray();
        Assert.Equal(2, all.Length);
        Assert.Equal(first.SuggestedSql, all[0].SuggestedSql);
        Assert.Contains("y = 2", all[1].SuggestedSql);
        Assert.Equal(all.Select(s => s.SuggestedSql), candidates.Select(s => s.SuggestedSql));
    }

    [Fact]
    public void RejectedAndSuccessfulMutationsCannotLeakBetweenPredicateCandidates()
    {
        const string sql = "SELECT id FROM public.a WHERE x = 1 AND y = 2 UNION ALL SELECT id FROM public.b WHERE z = 2";
        var rule = new MutatingProbeRule();
        var suggestions = rule.Suggest(sql).ToArray();
        Assert.Equal(2, suggestions.Length);
        Assert.All(suggestions, suggestion =>
        {
            Assert.Equal(sql, suggestion.OriginalSql);
            Assert.Contains("x = 1", suggestion.SuggestedSql);
            Assert.DoesNotContain("777", suggestion.SuggestedSql);
            Assert.Null(Parser.Parse(suggestion.SuggestedSql).Error);
        });
        Assert.Contains("y = 3", suggestions[0].SuggestedSql);
        Assert.Contains("z = 2", suggestions[0].SuggestedSql);
        Assert.Contains("y = 2", suggestions[1].SuggestedSql);
        Assert.Contains("z = 3", suggestions[1].SuggestedSql);
        Assert.Equal(suggestions.Select(s => s.SuggestedSql), rule.Suggest(sql).Select(s => s.SuggestedSql));
    }

    [Fact]
    public void MatchingPredicatesKeepTheirOwnScopeAndMetadataAfterOtherCandidatesAreRejected()
    {
        const string sql = "SELECT a.id FROM public.outer_items a WHERE a.keep = 1 AND a.amount + 2 > 10 " +
            "AND EXISTS (SELECT 1 FROM public.inner_items a WHERE a.keep = 2 AND a.amount + 3 > 20)";
        var suggestions = new ArithmeticEqualityRewriteRule().Suggest(sql).ToArray();
        Assert.Equal(2, suggestions.Length);
        Assert.Equal(new DatabaseColumnReference("public", "outer_items", "amount"), suggestions[0].MetadataRequirement!.Column);
        Assert.Equal(new DatabaseColumnReference("public", "inner_items", "amount"), suggestions[1].MetadataRequirement!.Column);
        Assert.Contains("a.amount > 8", suggestions[0].SuggestedSql);
        Assert.Contains("a.amount + 3", suggestions[0].SuggestedSql);
        Assert.Contains("a.amount + 2", suggestions[1].SuggestedSql);
        Assert.Contains("a.amount > 17", suggestions[1].SuggestedSql);
    }

    private sealed class MutatingProbeRule : PredicateRewriteRule
    {
        public int SuccessfulRewrites { get; private set; }
        protected override string RuleId => "MUTATING_PROBE";
        protected override string Title => "Teszt";
        protected override string Explanation => "Teszt";
        protected override string Preconditions => "Teszt";
        protected override Node? Rewrite(Node predicate)
        {
            if (predicate.BoolExpr is { Args.Count: > 0 } group)
            {
                // A sikertelen szabály is módosíthatja a saját példányát; ez nem érintheti a többi jelöltet.
                group.Args[0].AExpr.Rexpr.AConst.Ival.Ival = 777;
                return null;
            }
            if (predicate.AExpr?.Rexpr?.AConst?.Ival is not { Ival: 2 } number) return null;
            SuccessfulRewrites++;
            number.Ival = 3;
            return predicate;
        }
    }
}
