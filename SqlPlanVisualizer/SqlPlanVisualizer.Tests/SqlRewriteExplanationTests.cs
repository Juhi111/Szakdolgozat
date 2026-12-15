using System.Text.Json;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Models;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class SqlRewriteExplanationTests
{
    private static readonly string[] AutomaticRuleIds = ["ARITHMETIC_EQUALITY_REWRITE", "COUNT_EXISTENCE_REWRITE", "LIKE_LITERAL_REWRITE", "BOOLEAN_CASE_REWRITE",
        "DATE_CAST_RANGE_REWRITE", "YEAR_RANGE_REWRITE", "DATE_TRUNC_RANGE_REWRITE", "TO_CHAR_DATE_RANGE_REWRITE", "HAVING_GROUP_KEY_REWRITE", "OR_TO_IN_REWRITE", "SINGLETON_IN_REWRITE",
        "DUPLICATE_IN_REWRITE", "NOT_IN_EXISTS_REWRITE", "LEFT_JOIN_ANTI_REWRITE", "REDUNDANT_DISTINCT_REWRITE", "DISTINCT_JOIN_EXISTS_REWRITE", "DISTINCT_ROW_NUMBER_REWRITE"];

    [Fact]
    public void EveryAutomaticRuleExplainsTheChangeAndReasonWithoutTechnicalBoilerplate()
    {
        foreach (string rule in AutomaticRuleIds)
        {
            var suggestion = Suggestion(rule);
            var explanation = Assert.Single(suggestion.ExplanationSteps);
            Assert.Equal(rule, explanation.RuleId);
            Assert.NotEqual(suggestion.Explanation, suggestion.BriefExplanation);
            Assert.InRange(explanation.Change.Length, 15, 200);
            Assert.InRange(explanation.Reason.Length, 40, 550);
            Assert.InRange(explanation.UserCheck.Length, 0, 180);
            Assert.True(explanation.HasArticle);
            Assert.NotNull(SqlKnowledgeCatalog.Find(explanation.ArticleId));
            string display = suggestion.BriefExplanation + suggestion.UserCheck + explanation.Change + explanation.Reason;
            foreach (string jargon in new[] { "int32", "túlcsordulás", "kolláció", "REPEATABLE READ", "pg_catalog", "literál" })
                Assert.DoesNotContain(jargon, display, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void CombinedExplanationFollowsTheActualStepsInsteadOfShowingCombinedConditions()
    {
        var first = Suggestion("LIKE_LITERAL_REWRITE");
        var second = Suggestion("DATE_CAST_RANGE_REWRITE");
        var combined = Suggestion(SqlRewriteSuggestion.CombinedRuleId) with { AppliedSteps = [first, second, first] };
        Assert.Equal(new[] { first.RuleId, second.RuleId }, combined.ExplanationSteps.Select(e => e.RuleId));
        Assert.Contains("3 módosítást", combined.BriefExplanation);
        Assert.Equal(2, combined.ExplanationSteps[0].OccurrenceCount);
        Assert.Contains("2 helyen", combined.ExplanationSteps[0].DisplayTitle);
        Assert.Equal(1, combined.ExplanationSteps[1].OccurrenceCount);
        Assert.Equal(3, combined.AppliedSteps.Count);
        Assert.DoesNotContain("technical-precondition", combined.UserCheck);
        Assert.True(first.HasUserCheck);
        Assert.False(second.HasUserCheck);
        Assert.Equal(first.UserCheck, combined.UserCheck);
        Assert.Equal("technical-precondition", combined.Preconditions);
    }

    [Fact]
    public void OptionalChoicesExplainMeaningChangesAndRetainTheAutomaticBaseline()
    {
        var automatic = Suggestion("SINGLETON_IN_REWRITE");
        var experimental = Suggestion("EXPERIMENTAL_REWRITE") with
        {
            IsExperimental = true, ExperimentalBase = automatic, ExperimentalChoices = ["distinct", "case", "prefix", "columns"]
        };
        var steps = experimental.ExplanationSteps;
        Assert.Equal(5, steps.Count);
        Assert.Equal(automatic.RuleId, steps[0].RuleId);
        Assert.All(steps.Skip(1), step => { Assert.True(step.HasExample); Assert.True(step.HasUserCheck); Assert.True(step.HasArticle); Assert.NotNull(SqlKnowledgeCatalog.Find(step.ArticleId)); });
        Assert.Contains("többször", steps[1].UserCheck);
        Assert.Contains("Anna", steps[2].UserCheck);
        Assert.Contains("vadalma", steps[3].UserCheck);
        Assert.Contains("eltűnnek", steps[4].UserCheck);
        Assert.Contains("eredmény is megváltozhat", experimental.BriefExplanation);
    }

    [Fact]
    public void ReadabilityRulesDoNotPromiseAFasterPlan()
    {
        foreach (string rule in new[] { "OR_TO_IN_REWRITE", "SINGLETON_IN_REWRITE", "DUPLICATE_IN_REWRITE" })
        {
            var step = Assert.Single(Suggestion(rule).ExplanationSteps);
            Assert.True(step.Reason.Contains("olvashatóság") || step.Reason.Contains("egyszerűbb SQL") || step.Reason.Contains("nem jelent érezhető gyorsulást"));
            Assert.False(step.HasUserCheck);
        }
        Assert.Contains("index", Assert.Single(Suggestion("DATE_CAST_RANGE_REWRITE").ExplanationSteps).Reason);
        Assert.Contains("index", Assert.Single(Suggestion("ARITHMETIC_EQUALITY_REWRITE").ExplanationSteps).Reason);
    }

    [Fact]
    public void ExplanationPresentationDoesNotReplacePersistedEngineConditions()
    {
        var suggestion = Suggestion("ARITHMETIC_EQUALITY_REWRITE");
        var restored = JsonSerializer.Deserialize<SqlRewriteSuggestion>(JsonSerializer.Serialize(suggestion))!;
        Assert.Equal(suggestion.Explanation, restored.Explanation);
        Assert.Equal(suggestion.Preconditions, restored.Preconditions);
        Assert.Equal(suggestion.ExplanationSteps, restored.ExplanationSteps);
    }

    [Theory]
    [InlineData("DATE_CAST_RANGE_REWRITE")]
    [InlineData("YEAR_RANGE_REWRITE")]
    [InlineData("DATE_TRUNC_RANGE_REWRITE")]
    [InlineData("ARITHMETIC_EQUALITY_REWRITE")]
    public void PresentationOmitsTheExtraNoticeWithoutChangingEngineConditions(string ruleId)
    {
        var suggestion = Suggestion(ruleId);
        Assert.False(suggestion.HasUserCheck);
        Assert.False(Assert.Single(suggestion.ExplanationSteps).HasUserCheck);
        Assert.Equal("technical-precondition", suggestion.Preconditions);
    }

    [Fact]
    public void NumberLimitsAreExplainedOnlyWhereTheUserCanLearnTheTerm()
    {
        var article = SqlKnowledgeCatalog.Find("number-limits")!;
        Assert.Contains("int32", article.Explanation);
        Assert.Contains("hibát jelez", article.Explanation);
        Assert.Contains("túlcsordulás", article.Explanation);
        Assert.Contains(SqlKnowledgeText.Parse(SqlKnowledgeCatalog.ForRule("ARITHMETIC_EQUALITY_REWRITE")!.Caution), p => p.ArticleId == article.Id);
    }

    private static SqlRewriteSuggestion Suggestion(string id) => new()
    {
        RuleId = id, Title = "Title", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "technical-explanation", Preconditions = "technical-precondition"
    };
}
