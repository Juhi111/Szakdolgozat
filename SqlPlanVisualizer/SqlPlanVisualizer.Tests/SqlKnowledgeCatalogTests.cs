using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class SqlKnowledgeCatalogTests
{
    [Fact]
    public void EveryRewriteAndFindingHasAConciseExplanation()
    {
        var ids = SqlKnowledgeCatalog.Articles.SelectMany(a => a.RuleIds)
            .Concat(FindingTextCatalog.RuleIds).Concat(RuleCatalog.Entries.Select(r => r.RuleId)).Distinct().OrderBy(id => id).ToArray();
        Assert.Equal(ids, RuleCatalog.Classifications.Select(r => r.RuleId).OrderBy(id => id));
        foreach (var classification in RuleCatalog.Classifications)
        {
            string id = classification.RuleId;
            Assert.Same(classification, RuleCatalog.Classify(id));
            Assert.False(string.IsNullOrWhiteSpace(classification.FamilyName));
            Assert.False(string.IsNullOrWhiteSpace(classification.ApplicationName));
            Assert.False(string.IsNullOrWhiteSpace(classification.OfflineDescription));
            var article = SqlKnowledgeCatalog.ForRule(id);
            Assert.NotNull(article);
            Assert.False(string.IsNullOrWhiteSpace(article.Explanation), id);
            Assert.False(string.IsNullOrWhiteSpace(article.Caution), id);
        }
        Assert.Null(RuleCatalog.Classify("UNKNOWN"));
        Assert.Equal(RuleCatalog.Entries.Count, RuleCatalog.Entries.Select(r => r.RuleId).Distinct().Count());
        Assert.All(RuleCatalog.Entries, r =>
        {
            Assert.NotEmpty(r.Detection);
            Assert.NotEmpty(r.Suppression);
            Assert.NotEmpty(r.RewriteConditions);
            Assert.NotEmpty(r.PlanEvidence);
            Assert.StartsWith("https://www.postgresql.org/", r.DocumentationUrl);
        });
        Assert.Equal(38, SqlKnowledgeCatalog.Articles.Count(a => a.Category == SqlKnowledgeCatalog.Rewrites));
        Assert.Equal(SqlKnowledgeCatalog.Articles.Count, SqlKnowledgeCatalog.Articles.Select(a => a.Id).Distinct().Count());
        Assert.All(SqlKnowledgeCatalog.Articles.Where(a => a.Category == SqlKnowledgeCatalog.Rewrites), a => Assert.InRange((a.Explanation + a.Caution).Length, 1, 850));
    }
    [Fact]
    public void ConceptLinksResolveAndIndexExplanationReachesBTree()
    {
        foreach (var article in SqlKnowledgeCatalog.Articles)
            foreach (var link in SqlKnowledgeText.Parse(article.Explanation).Concat(SqlKnowledgeText.Parse(article.Caution))
                .Concat(article.Sections.SelectMany(section => SqlKnowledgeText.Parse(section.Text))).Where(p => p.ArticleId is not null))
                Assert.NotNull(SqlKnowledgeCatalog.Find(link.ArticleId));
        Assert.Contains(SqlKnowledgeText.Parse(SqlKnowledgeCatalog.ForRule("DATE_CAST_RANGE_REWRITE")!.Explanation), p => p.ArticleId == "btree");
        Assert.Contains(SqlKnowledgeText.Parse(SqlKnowledgeCatalog.Find("index")!.Explanation), p => p.ArticleId == "btree");
    }
    [Theory]
    [InlineData("b fa", "btree")]
    [InlineData("sorszamozas", "rewrite-distinct_row_number_rewrite")]
    [InlineData("YEAR_RANGE_REWRITE", "rewrite-year_range_rewrite")]
    public void SearchAcceptsAccentFreeWordsAndRuleIds(string search, string id)
        => Assert.Contains(SqlKnowledgeCatalog.Search(search), a => a.Id == id);
    [Fact]
    public void AlternativesAndNullSensitiveRulesStateTheirLimits()
    {
        Assert.Contains("lassabb", SqlKnowledgeCatalog.ForRule("DISTINCT_ROW_NUMBER_REWRITE")!.Caution);
        Assert.Contains("NULL", SqlKnowledgeCatalog.ForRule("NOT_IN_EXISTS_REWRITE")!.Caution);
        Assert.Contains("nem garantált", SqlKnowledgeCatalog.ForRule("LIKE_LITERAL_REWRITE")!.Caution);
        Assert.Null(SqlKnowledgeCatalog.ForRule("UNKNOWN"));
        Assert.Empty(SqlKnowledgeCatalog.Search("nincsenilyenfogalom123"));
    }
    [Fact]
    public void TextParserOnlyRecognizesLocalConceptLinks()
    {
        var parts = SqlKnowledgeText.Parse("Az [index](concept:index) segíthet. [Web](https://example.com)").ToArray();
        Assert.Equal("index", Assert.Single(parts.Where(p => p.ArticleId is not null)).ArticleId);
        Assert.Equal("Az index segíthet. [Web](https://example.com)", string.Concat(parts.Select(p => p.Text)));
        Assert.Empty(SqlKnowledgeText.Parse(null));
    }

    [Fact]
    public void ArticlesHaveReadableTitlesAndBelongToTheTopicGroups()
    {
        Assert.Equal(new[] { SqlKnowledgeCatalog.Basics, SqlKnowledgeCatalog.Rewrites, SqlKnowledgeCatalog.SqlObservations, SqlKnowledgeCatalog.ExplainNodes, SqlKnowledgeCatalog.ExplainObservations }, SqlKnowledgeCatalog.Categories);
        Assert.All(SqlKnowledgeCatalog.Categories, category => Assert.Contains(SqlKnowledgeCatalog.Articles, article => article.Category == category));
        Assert.All(SqlKnowledgeCatalog.Articles, article =>
        {
            Assert.Contains(article.Category, SqlKnowledgeCatalog.Categories);
            Assert.False(string.IsNullOrWhiteSpace(article.Title));
            Assert.DoesNotContain(article.Title, article.RuleIds);
            Assert.NotEqual(article.Explanation.TrimEnd('.'), article.Title);
        });
        Assert.Equal("Összefűzött szöveg a szűrésben", SqlKnowledgeCatalog.ForRule("CONCATENATION_IN_PREDICATE")!.Title);
        Assert.Equal(SqlKnowledgeCatalog.Basics, SqlKnowledgeCatalog.Find("index")!.Category);
        Assert.Equal(SqlKnowledgeCatalog.Rewrites, SqlKnowledgeCatalog.ForRule("YEAR_RANGE_REWRITE")!.Category);
        Assert.Equal(SqlKnowledgeCatalog.SqlObservations, SqlKnowledgeCatalog.ForRule("CASE_IN_PREDICATE")!.Category);
        Assert.Equal(SqlKnowledgeCatalog.ExplainObservations, SqlKnowledgeCatalog.ForRule("SORT_SPILL")!.Category);
        Assert.Equal(SqlKnowledgeCatalog.ExplainObservations, SqlKnowledgeCatalog.ForRule("HIGH_HEAP_FETCHES")!.Category);
    }

    [Fact]
    public void ExpandedArticleSectionsStaySeparateFromTheBriefExplanations()
    {
        Assert.All(SqlKnowledgeCatalog.Articles, article =>
        {
            Assert.True(article.Sections.Count >= 2, article.Id);
            Assert.All(article.Sections, section =>
            {
                Assert.False(string.IsNullOrWhiteSpace(section.Title), article.Id);
                Assert.False(string.IsNullOrWhiteSpace(section.Text), article.Id);
                Assert.NotEqual(article.Explanation, section.Text);
            });
        });
        var index = SqlKnowledgeCatalog.Find("index")!;
        Assert.DoesNotContain("customer_id = 42", index.Explanation);
        Assert.Contains(index.Sections, section => section.Text.Contains("customer_id = 42", StringComparison.Ordinal));
        Assert.All(KnowledgeCatalog.Articles, source =>
        {
            var imported = SqlKnowledgeCatalog.Find(source.Id)!;
            Assert.Equal(source.Sections, imported.Sections);
            Assert.Equal(source.Id, imported.DetailedArticleId);
            Assert.Equal(source.RuleIds, imported.RuleIds);
        });
    }

    [Theory]
    [InlineData("karakterharmasok", "trigram-search")]
    [InlineData("customer_id = 42", "index")]
    [InlineData("GroupAggregate", "explain-node-aggregate")]
    [InlineData("Heap Fetches", "explain-node-index-only-scan")]
    public void SearchIncludesTheExpandedSections(string search, string id)
        => Assert.Contains(SqlKnowledgeCatalog.Search(search), article => article.Id == id);

    [Fact]
    public void YearRewriteExplainsTheCurrentDirectParameterRange()
    {
        var year = SqlKnowledgeCatalog.ForRule("YEAR_RANGE_REWRITE")!;
        Assert.Contains("1–9998", year.Caution);
        Assert.Contains("NULL", year.Caution);
        Assert.DoesNotContain("eredeti feltételt használjuk", year.Caution);
    }

    [Fact]
    public void FactoryKeepsExistingRuleTypesAndExecutionOrder()
    {
        string[] names = ["ArithmeticEqualityRewriteRule",
            "CountExistenceRewriteRule",
            "LikeLiteralRewriteRule",
            "BooleanCaseRewriteRule",
            "DateCastRangeRewriteRule",
            "YearRangeRewriteRule",
            "DateTruncRangeRewriteRule",
            "FormattedDateRangeRewriteRule",
            "HavingGroupKeyRewriteRule",
            "OrToInRewriteRule",
            "SingletonInRewriteRule",
            "DuplicateInRewriteRule",
            "NotInExistsRewriteRule",
            "LeftJoinAntiRewriteRule",
            "RedundantDistinctRewriteRule",
            "DistinctJoinExistsRewriteRule",
            "AggregateFilterRewriteRule",
            "RedundantGroupByRewriteRule",
            "InnerOrderByRewriteRule",
            "UnionAllRewriteRule",
            "CteInliningRewriteRule",
            "PreAggregateJoinRewriteRule",
            "ScalarAggregateJoinRewriteRule",
            "CoalesceFilterRewriteRule",
            "GroupedDistinctRewriteRule",
            "ExistsSimplificationRewriteRule",
            "MergeInRewriteRule",
            "LeftJoinInnerRewriteRule",
            "AndToNotInRewriteRule",
            "DuplicateOrderByRewriteRule",
            "CountConstantRewriteRule",
            "DistinctRowNumberRewriteRule"];
        var rules = SqlRewriteRuleFactory.CreateDefault();
        Assert.Equal(names, rules.Select(rule => rule.GetType().Name));
        Assert.Equal(RuleCatalog.EngineRewrites.Select(rule => rule.Application == RuleApplication.Alternative ? RewriteOutput.Alternative : RewriteOutput.Automatic), rules.Select(rule => rule.Output));
        Assert.Equal(32, RuleCatalog.EngineRewrites.Count);
        Assert.Equal(RuleCatalog.Classifications.Where(r => r.Application is RuleApplication.Automatic or RuleApplication.Conditional or RuleApplication.Alternative), RuleCatalog.EngineRewrites);
        Assert.Equal(4, RuleCatalog.EngineRewrites.Count(r => r.Application == RuleApplication.Alternative));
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
        var relational = new[] { "NOT_IN_EXISTS_REWRITE", "LEFT_JOIN_ANTI_REWRITE", "REDUNDANT_DISTINCT_REWRITE", "DISTINCT_JOIN_EXISTS_REWRITE", "REDUNDANT_GROUP_BY_REWRITE", "DISJOINT_UNION_ALL_REWRITE", "PREAGGREGATE_JOIN_REWRITE", "SCALAR_AGGREGATE_JOIN_REWRITE", "COALESCE_FILTER_REWRITE", "MERGE_IN_REWRITE", "LEFT_JOIN_INNER_REWRITE" };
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
