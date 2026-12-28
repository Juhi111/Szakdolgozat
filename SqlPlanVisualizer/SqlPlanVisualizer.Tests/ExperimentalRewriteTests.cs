using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using Xunit;
namespace SqlPlanVisualizer.Tests;

public class ExperimentalRewriteTests
{
    [Fact]
    public void DiscoveryOnlyOffersPresentSupportedPatternsAndExactPredicates()
    {
        Assert.Empty(ExperimentalRewriteService.Discover("SELECT id FROM customers WHERE id > 10", null));
        Assert.Empty(ExperimentalRewriteService.Discover("SELECT 'DISTINCT lower(x) LIKE % *' AS note FROM customers", null));
        var candidates = ExperimentalRewriteService.Discover("SELECT email FROM customers WHERE lower(email) LIKE '%gmail.com'", null);
        Assert.Equal(new[] { "case", "prefix" }, candidates.Select(c => c.Key));
        Assert.All(candidates, c => Assert.Contains("lower(email) LIKE '%gmail.com'", c.AffectedSql));
        Assert.DoesNotContain(ExperimentalRewriteService.Discover("SELECT email FROM customers WHERE email ILIKE '%x'", null), c => c.Key == "prefix");
    }

    [Fact]
    public void DiscoveryUsesAutomaticBaselineAndDoesNotOfferAlreadyRemovedDistinct()
    {
        const string sql = "SELECT DISTINCT email FROM customers";
        var automatic = new SqlRewriteSuggestion { RuleId = "test", Title = "test", OriginalSql = sql, SuggestedSql = "SELECT email FROM customers", Explanation = "", Preconditions = "" };
        Assert.Empty(ExperimentalRewriteService.Discover(sql, automatic));
    }

    [Theory]
    [InlineData("SELECT * FROM customers")]
    [InlineData("SELECT c.* FROM customers c")]
    [InlineData("SELECT c.*, c.id AS customer_key FROM customers c")]
    [InlineData("SELECT c.id AS customer_key, c.*, 1 AS marker FROM customers c")]
    [InlineData("SELECT c.*, o.* FROM customers c JOIN orders o ON o.customer_id = c.id")]
    public void EveryOuterWildcardOffersExplicitColumnSelection(string sql)
    {
        var option = Assert.Single(ExperimentalRewriteService.Discover(sql, null), candidate => candidate.Key == "columns");
        Assert.Equal("SELECT * cseréje oszlopokra", option.Title);
        Assert.Contains("SELECT ", option.AffectedSql);
        Assert.Throws<ArgumentException>(() => ExperimentalRewriteService.Create(sql, null, ["columns"]));
    }

    [Fact]
    public void ColumnSelectionReplacesStarsOnceAndPreservesExplicitTargetsAndClauses()
    {
        const string sql = "SELECT c.id AS kept, c.*, 1 AS marker, o.* FROM customers c JOIN orders o ON o.customer_id = c.id WHERE o.amount > 10 ORDER BY kept";
        var result = ExperimentalRewriteService.Create(sql, null, ["columns"], "c.email, o.amount");
        Assert.True(result.IsExperimental);
        Assert.Equal(sql, result.OriginalSql);
        Assert.Contains("SELECT c.id AS kept, c.email, o.amount, 1 AS marker", result.SuggestedSql);
        Assert.Contains("JOIN orders o ON o.customer_id = c.id", result.SuggestedSql);
        Assert.Contains("WHERE o.amount > 10 ORDER BY kept", result.SuggestedSql);
        Assert.DoesNotContain("*", result.SuggestedSql);
        Assert.Equal(result.SuggestedSql, Assert.Single(ExperimentalRewriteService.MeasurementSteps(result)).SuggestedSql);
    }

    [Theory]
    [InlineData("SELECT count(*) FROM customers")]
    [InlineData("SELECT 2 * c.id AS doubled FROM customers c")]
    [InlineData("SELECT '*' AS note FROM customers")]
    public void NonProjectionStarsAreNotColumnChoices(string sql)
    {
        Assert.DoesNotContain(ExperimentalRewriteService.Discover(sql, null), candidate => candidate.Key == "columns");
        Assert.Empty(ExperimentalRewriteService.NestedWildcardAdvice(sql, null));
    }

    [Fact]
    public void NestedStarsHaveVisibleAdviceAndAreNotSilentlyRewritten()
    {
        const string nestedOnly = "WITH c AS (SELECT * FROM customers) SELECT c.id FROM c";
        Assert.DoesNotContain(ExperimentalRewriteService.Discover(nestedOnly, null), candidate => candidate.Key == "columns");
        Assert.Contains("Belső SELECT", ExperimentalRewriteService.NestedWildcardAdvice(nestedOnly, null));
        Assert.Throws<ArgumentException>(() => ExperimentalRewriteService.Create(nestedOnly, null, ["columns"], "id"));
        const string both = "SELECT c.* FROM (SELECT * FROM customers) c";
        var result = ExperimentalRewriteService.Create(both, null, ["columns"], "c.id");
        Assert.Contains("SELECT c.id FROM (SELECT * FROM customers) c", result.SuggestedSql);
        Assert.Contains("Belső SELECT", ExperimentalRewriteService.NestedWildcardAdvice(both, null));
    }

    [Fact]
    public void OptInChoicesComposeAndKeepOriginal()
    {
        const string sql = "SELECT DISTINCT * FROM customers c WHERE lower(c.email) LIKE '%gmail.com' AND c.id + 10 > 20";
        var result = ExperimentalRewriteService.Create(sql, null, ["distinct", "case", "prefix", "columns"], "c.id, c.email");
        Assert.True(result.IsExperimental);
        Assert.Equal(sql, result.OriginalSql);
        Assert.DoesNotContain("DISTINCT", result.SuggestedSql);
        Assert.DoesNotContain("lower(", result.SuggestedSql);
        Assert.DoesNotContain("%gmail", result.SuggestedSql);
        Assert.Contains("c.id, c.email", result.SuggestedSql);
        Assert.Equal(result.SuggestedSql, ExperimentalRewriteService.Create(sql, null, result.ExperimentalChoices, result.ExperimentalColumns).SuggestedSql);
    }
    [Fact]
    public void AutomaticChangesArePreservedAndExperimentalChoicesRemainSeparate()
    {
        const string sql = "SELECT DISTINCT * FROM customers c WHERE c.id + 10 > 20";
        var automatic = new ArithmeticEqualityRewriteRule().Suggest(sql).First();
        var result = ExperimentalRewriteService.Create(sql, automatic, ["distinct"]);
        Assert.Contains("c.id > 10", result.SuggestedSql);
        Assert.Same(automatic, result.ExperimentalBase);
        Assert.Empty(result.AppliedSteps);
    }
    [Theory]
    [InlineData("SELECT DISTINCT ON (id) id FROM customers", "distinct")]
    [InlineData("SELECT * FROM customers WHERE custom.lower(email) = 'a'", "case")]
    [InlineData("SELECT * FROM customers WHERE email LIKE '%a' ESCAPE '!'", "prefix")]
    [InlineData("SELECT * FROM customers WHERE email LIKE 'abc'", "prefix")]
    public void UnsupportedShapesDoNotSilentlyChangeSql(string sql, string choice) => Assert.Throws<ArgumentException>(() => ExperimentalRewriteService.Create(sql, null, [choice]));
    [Theory]
    [InlineData("id; DELETE FROM customers")]
    [InlineData("id FROM customers")]
    [InlineData("id OFFSET 1")]
    [InlineData("*")]
    [InlineData("lower(email)")]
    public void ColumnInputOnlyAcceptsColumnReferences(string columns) => Assert.ThrowsAny<Exception>(() => ExperimentalRewriteService.Create("SELECT * FROM customers", null, ["columns"], columns));
    [Fact]
    public async Task PreflightRejectsTamperedExperimentalSql()
    {
        const string sql = "SELECT DISTINCT * FROM customers";
        var suggestion = ExperimentalRewriteService.Create(sql, null, ["distinct"]) with
        {
            SuggestedSql = "SELECT 123"
        };
        var options = new SqlPlanVisualizer.Core.Models.Database.DatabaseConnectionOptions { Database = "test", Username = "reader" };
        var plan = new ExecutionPlan(1, new()) { Origin = new() { Source = PlanSourceKind.Database, SqlText = sql, StatementIndex = 1, Host = options.Host, Port = options.Port, Database = options.Database, Schema = options.Schema, Username = options.Username } };
        var original = new CombinedAnalysisResult(new(new()
        {
            StatementIndex = 1
        }, plan), [], []);
        var service = new SqlPlanVisualizer.Infrastructure.PostgreSql.SqlRewriteComparisonService(null!, null!, null!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CheckMetadataAsync(original, suggestion, options, ""));
    }
    [Fact]
    public void ExperimentalDifferenceIsNotPresentedAsAnAutomaticRewriteFailure()
    {
        var suggestion = ExperimentalRewriteService.Create("SELECT DISTINCT * FROM customers", null, ["distinct"]);
        var plan = new ExecutionPlan(1, new());
        var original = new CombinedAnalysisResult(new(new()
        {
            StatementIndex = 1
        }, plan), [], []);
        var comparison = new SqlRewriteComparison(original, suggestion, plan, [], [], new() { StatementIndex = 1 }) { Execution = new(new(ResultCheckStatus.Different, "Eltérő sorok", 1, 2), new(Enumerable.Range(1, 3).Select(i => new BenchmarkSample(i, true, 10, 1))), "", "", DateTimeOffset.UtcNow) };
        Assert.StartsWith("Az eredmény megváltozott", comparison.EquivalenceStatus);
        Assert.Contains("Kísérleti", comparison.PerformanceAssessment);
        Assert.DoesNotContain("kedvezőbbnek", comparison.PerformanceAssessment);
    }
    [Fact]
    public void SmallGroupsAreHiddenButRetainedAndLoopsInfluenceImportance()
    {
        var small = new PlanNode { NodeType = "Bitmap Index Scan", ActualTotalTime = .001, ActualLoops = 1 };
        var repeated = new PlanNode { NodeType = "Index Scan", ActualTotalTime = .1, ActualLoops = 1000 };
        var root = new PlanNode { NodeType = "Aggregate", ActualTotalTime = 100, ActualLoops = 1, Children = [small, repeated] };
        var plan = new ExecutionPlan(1, root);
        var original = new CombinedAnalysisResult(new(new()
        {
            StatementIndex = 1
        }, plan), [], []);
        var suggestion = new SqlRewriteSuggestion { RuleId = "X", Title = "X", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" };
        var comparison = new SqlRewriteComparison(original, suggestion, plan, [], [], new() { StatementIndex = 1 });
        Assert.DoesNotContain(comparison.HighlightedPlanChanges, c => c.Key == "Bitmap Index Scan");
        Assert.Contains(comparison.AdditionalPlanChanges, c => c.Key == "Bitmap Index Scan");
        Assert.Contains(comparison.HighlightedPlanChanges, c => c.Key == "Index Scan");
    }
}
