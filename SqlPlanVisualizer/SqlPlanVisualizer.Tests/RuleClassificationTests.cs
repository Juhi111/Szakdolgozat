using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RuleClassificationTests
{
    [Fact]
    public void EveryDocumentedRuleHasOneClassificationAndEveryClassificationHasAnArticle()
    {
        var ids = SqlKnowledgeCatalog.Articles.SelectMany(a => a.RuleIds)
            .Concat(FindingTextCatalog.RuleIds).Concat(RuleCatalog.Entries.Select(r => r.RuleId)).Distinct().OrderBy(id => id).ToArray();
        Assert.Equal(ids, RuleCatalog.Classifications.Select(r => r.RuleId).OrderBy(id => id));
        Assert.All(RuleCatalog.Classifications, r =>
        {
            Assert.Same(r, RuleCatalog.Classify(r.RuleId));
            Assert.NotNull(SqlKnowledgeCatalog.ForRule(r.RuleId));
            Assert.False(string.IsNullOrWhiteSpace(r.FamilyName));
            Assert.False(string.IsNullOrWhiteSpace(r.ApplicationName));
            Assert.False(string.IsNullOrWhiteSpace(r.OfflineDescription));
        });
        Assert.Null(RuleCatalog.Classify("UNKNOWN"));
    }

    [Fact]
    public void FactoryKeepsExistingRuleTypesAndExecutionOrder()
    {
        string[] names = ["ArithmeticEqualityRewriteRule", "CountExistenceRewriteRule", "LikeLiteralRewriteRule", "BooleanCaseRewriteRule",
            "DateCastRangeRewriteRule", "YearRangeRewriteRule", "DateTruncRangeRewriteRule", "FormattedDateRangeRewriteRule",
            "HavingGroupKeyRewriteRule", "OrToInRewriteRule", "SingletonInRewriteRule", "DuplicateInRewriteRule",
            "NotInExistsRewriteRule", "LeftJoinAntiRewriteRule", "RedundantDistinctRewriteRule", "DistinctJoinExistsRewriteRule", "DistinctRowNumberRewriteRule"];
        var rules = SqlRewriteRuleFactory.CreateDefault();
        Assert.Equal(names, rules.Select(rule => rule.GetType().Name));
        Assert.Equal(RuleCatalog.EngineRewrites.Select(rule => rule.Application == RuleApplication.Alternative ? RewriteOutput.Alternative : RewriteOutput.Automatic), rules.Select(rule => rule.Output));
        Assert.Equal(17, RuleCatalog.EngineRewrites.Count);
        Assert.Equal(RuleCatalog.Classifications.Where(r => r.IsEngineRule), RuleCatalog.EngineRewrites);
        Assert.Single(RuleCatalog.EngineRewrites.Where(r => r.Application == RuleApplication.Alternative));
    }

    [Fact]
    public void TypeAndKeyRequirementsMatchExistingRulesAndOfflineAvailability()
    {
        var typeRequirements = new Dictionary<string, RewriteTypeRequirement>
        {
            ["ARITHMETIC_EQUALITY_REWRITE"] = RewriteTypeRequirement.IntegerOrNumeric,
            ["LIKE_LITERAL_REWRITE"] = RewriteTypeRequirement.Text,
            ["BOOLEAN_CASE_REWRITE"] = RewriteTypeRequirement.Boolean,
            ["DATE_CAST_RANGE_REWRITE"] = RewriteTypeRequirement.DateTimestampOrTimestampTz,
            ["YEAR_RANGE_REWRITE"] = RewriteTypeRequirement.DateTimestampOrTimestampTz,
            ["DATE_TRUNC_RANGE_REWRITE"] = RewriteTypeRequirement.Timestamp,
            ["TO_CHAR_DATE_RANGE_REWRITE"] = RewriteTypeRequirement.Timestamp
        };
        var relational = new[] { "NOT_IN_EXISTS_REWRITE", "LEFT_JOIN_ANTI_REWRITE", "REDUNDANT_DISTINCT_REWRITE", "DISTINCT_JOIN_EXISTS_REWRITE" };
        foreach (var r in RuleCatalog.EngineRewrites)
        {
            Assert.Equal(typeRequirements.ContainsKey(r.RuleId), RewriteColumnResolver.RequiresTypeCheck(r.RuleId));
            Assert.Equal(relational.Contains(r.RuleId), RelationalRewriteRule.IsRelationalRule(r.RuleId));
            if (typeRequirements.TryGetValue(r.RuleId, out var type))
            {
                Assert.Equal(type, r.RequiredType);
                Assert.Equal(OfflineRewriteAvailability.TypeUnverified, r.Offline);
                Assert.True(r.CanSuggestOffline);
            }
            if (relational.Contains(r.RuleId))
            {
                Assert.Equal(OfflineRewriteAvailability.MetadataRequired, r.Offline);
                Assert.False(r.CanSuggestOffline);
            }
        }
        Assert.Equal(OfflineRewriteAvailability.ProjectionDependent, RuleCatalog.Classify("DISTINCT_ROW_NUMBER_REWRITE")!.Offline);
        Assert.Equal(RuleApplication.Experimental, RuleCatalog.Classify("EXPERIMENTAL_COLUMNS_REWRITE")!.Application);
        Assert.False(RuleCatalog.Classify("EXPERIMENTAL_COLUMNS_REWRITE")!.CanSuggestOffline);
        Assert.Equal(RuleApplication.Diagnostic, RuleCatalog.Classify("SELECT_STAR")!.Application);
    }
}
