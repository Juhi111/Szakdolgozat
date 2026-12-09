using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Knowledge;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class SqlKnowledgeCatalogTests
{
    [Fact]
    public void EveryRewriteAndFindingHasAConciseExplanation()
    {
        string[] rewriteIds = ["ARITHMETIC_EQUALITY_REWRITE", "COUNT_EXISTENCE_REWRITE", "LIKE_LITERAL_REWRITE", "BOOLEAN_CASE_REWRITE",
            "DATE_CAST_RANGE_REWRITE", "YEAR_RANGE_REWRITE", "DATE_TRUNC_RANGE_REWRITE", "TO_CHAR_DATE_RANGE_REWRITE", "HAVING_GROUP_KEY_REWRITE", "OR_TO_IN_REWRITE",
            "SINGLETON_IN_REWRITE", "DUPLICATE_IN_REWRITE", "NOT_IN_EXISTS_REWRITE", "LEFT_JOIN_ANTI_REWRITE", "REDUNDANT_DISTINCT_REWRITE",
            "DISTINCT_JOIN_EXISTS_REWRITE", "DISTINCT_ROW_NUMBER_REWRITE"];
        foreach (var id in rewriteIds.Concat(FindingTextCatalog.RuleIds).Concat(RuleCatalog.Entries.Select(r => r.RuleId)))
        {
            var article = SqlKnowledgeCatalog.ForRule(id);
            Assert.NotNull(article);
            Assert.False(string.IsNullOrWhiteSpace(article.Explanation), id);
            Assert.False(string.IsNullOrWhiteSpace(article.Caution), id);
        }
        Assert.Equal(23, SqlKnowledgeCatalog.Articles.Count(a => a.Category == SqlKnowledgeCatalog.Rewrites));
        Assert.Equal(SqlKnowledgeCatalog.Articles.Count, SqlKnowledgeCatalog.Articles.Select(a => a.Id).Distinct().Count());
        Assert.All(SqlKnowledgeCatalog.Articles.Where(a => a.Category == SqlKnowledgeCatalog.Rewrites), a => Assert.InRange((a.Explanation + a.Caution).Length, 1, 850));
    }
    [Fact]
    public void ConceptLinksResolveAndIndexExplanationReachesBTree()
    {
        foreach (var article in SqlKnowledgeCatalog.Articles)
            foreach (var link in SqlKnowledgeText.Parse(article.Explanation).Concat(SqlKnowledgeText.Parse(article.Caution)).Where(p => p.ArticleId is not null))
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
}
