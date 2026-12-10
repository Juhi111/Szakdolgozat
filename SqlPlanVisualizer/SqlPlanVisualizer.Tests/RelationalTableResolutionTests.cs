using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public partial class RelationalTableResolutionTests
{
    [Theory]
    [InlineData(RelationalRewriteTests.NotIn)]
    [InlineData(RelationalRewriteTests.Anti)]
    [InlineData(RelationalRewriteTests.Distinct)]
    [InlineData(RelationalRewriteTests.Join)]
    public async Task ResolvedUnqualifiedTables_CreatePinnedSchemaRewrite(string qualified)
    {
        string sql = qualified.Replace("lab.", "");
        var snapshot = Snapshot("lab");
        var tables = new[] { (await snapshot.GetTableAsync(Options(), "", new(null, "customers")))!,
            (await snapshot.GetTableAsync(Options(), "", new(null, "orders")))! };
        var suggestion = Assert.Single(RelationalRewriteTests.Suggest(sql, tables));
        Assert.Equal(sql, suggestion.OriginalSql);
        Assert.Contains("lab.customers", suggestion.SuggestedSql);
        if (sql.Contains("orders"))
            Assert.Contains("lab.orders", suggestion.SuggestedSql);
        Assert.True(new PostgreSqlQueryService().ParseSummary(suggestion.SuggestedSql).IsSuccess);
    }

    [Fact]
    public async Task Snapshot_PreservesBindingsThroughDeduplicationWithoutMutatingSource()
    {
        var table = RelationalRewriteTests.Table("customers");
        var snapshot = new AnalysisMetadataSnapshotReader(Options(), new Dictionary<DatabaseTableReference, DatabaseTableMetadata?>
        {
            [new("lab", "customers")] = table,
            [new(null, "customers")] = RelationalRewriteTests.Table("customers")
        });
        var qualified = await snapshot.GetTableAsync(Options(), "", new("lab", "customers"));
        var unqualified = await snapshot.GetTableAsync(Options(), "", new(null, "customers"));
        Assert.Same(qualified, unqualified);
        Assert.Contains(new DatabaseTableReference(null, "customers"), qualified!.ResolvedReferences);
        Assert.Contains(new DatabaseTableReference("lab", "customers"), qualified.ResolvedReferences);
        Assert.Empty(table.ResolvedReferences);
        Assert.Single(RelationalRewriteTests.Suggest("SELECT DISTINCT c.id FROM customers c", qualified, unqualified!));
    }

    [Fact]
    public void SameNameFromOtherSchema_DoesNotSupplyItsPrimaryKey()
    {
        var bound = RelationalRewriteTests.Table("customers", valid: false).WithResolvedReferences([new(null, "customers")]);
        var unrelated = RelationalRewriteTests.Table("customers", schema: "other");
        Assert.Empty(RelationalRewriteTests.Suggest("SELECT DISTINCT c.id FROM customers c", bound, unrelated));
        Assert.Single(RelationalRewriteTests.Suggest("SELECT DISTINCT c.id FROM other.customers c", bound, unrelated));
    }

    [Fact]
    public void QuotedUnqualifiedName_PreservesCaseAndIdentifierQuoting()
    {
        var table = RelationalRewriteTests.Table("Odd Table", schema: "Odd Schema").WithResolvedReferences([new(null, "Odd Table")]);
        var suggestion = Assert.Single(RelationalRewriteTests.Suggest("SELECT DISTINCT q.id FROM \"Odd Table\" q", table));
        Assert.Contains("\"Odd Schema\".\"Odd Table\"", suggestion.SuggestedSql);
        Assert.True(new PostgreSqlQueryService().ParseSummary(suggestion.SuggestedSql).IsSuccess);
    }

    [Fact]
    public void ConflictingBindings_DoNotGuessSchema()
    {
        var first = RelationalRewriteTests.Table("customers").WithResolvedReferences([new(null, "customers")]);
        var second = RelationalRewriteTests.Table("customers", schema: "other").WithResolvedReferences([new(null, "customers")]);
        Assert.Empty(RelationalRewriteTests.Suggest("SELECT DISTINCT c.id FROM customers c", first, second));
    }

    [Theory]
    [InlineData("WITH customers AS (SELECT id FROM lab.orders) SELECT DISTINCT c.id FROM customers c")]
    [InlineData("WITH x AS (WITH customers AS (SELECT id FROM lab.orders) SELECT DISTINCT id FROM customers) SELECT * FROM x")]
    public void CteShadowing_DoesNotUsePhysicalTableMetadata(string sql)
    {
        var customers = RelationalRewriteTests.Table("customers").WithResolvedReferences([new(null, "customers")]);
        Assert.Empty(RelationalRewriteTests.Suggest(sql, customers, RelationalRewriteTests.Table("orders")));
    }

    [Theory]
    [InlineData(false, MetadataCheckStatus.Passed)]
    [InlineData(true, MetadataCheckStatus.Failed)]
    public async Task FreshPreflight_RechecksOriginalNameResolution(bool changedSchema, MetadataCheckStatus expected)
    {
        const string sql = "SELECT DISTINCT c.id FROM customers c";
        var originalTable = (await Snapshot("lab").GetTableAsync(Options(), "", new(null, "customers")))!;
        var suggestion = Assert.Single(RelationalRewriteTests.Suggest(sql, originalTable));
        var service = new SqlRewriteComparisonService(new UnusedExplain(), new SqlAnalysisService([]), new PlanAnalysisService([]),
            relationalMetadataService: Snapshot(changedSchema ? "other" : "lab"));
        var check = await service.CheckSuggestionMetadataAsync(suggestion, Options(), "");
        Assert.Equal(expected, check.Status);
    }

    [Fact]
    public async Task CombinedRewrite_KeepsQualifiedTableIdentityAcrossStepsAndFreshPreflight()
    {
        const string sql = "SELECT DISTINCT c.id FROM customers c WHERE c.id NOT IN (SELECT o.customer_id FROM orders o)";
        var snapshot = Snapshot("lab");
        var tables = new[] { (await snapshot.GetTableAsync(Options(), "", new(null, "customers")))!,
            (await snapshot.GetTableAsync(Options(), "", new(null, "orders")))! };
        var suggestion = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(tables)).SuggestCombined(sql);
        Assert.NotNull(suggestion);
        Assert.Equal(2, suggestion.AppliedSteps.Count);
        Assert.Equal(suggestion.AppliedSteps[0].SuggestedSql, suggestion.AppliedSteps[1].OriginalSql);
        Assert.Contains("lab.customers", suggestion.SuggestedSql);
        Assert.Contains("lab.orders", suggestion.SuggestedSql);
        var service = new SqlRewriteComparisonService(new UnusedExplain(), new SqlAnalysisService([]), new PlanAnalysisService([]), relationalMetadataService: snapshot);
        Assert.Equal(MetadataCheckStatus.Passed, (await service.CheckSuggestionMetadataAsync(suggestion, Options(), "")).Status);
    }

    private static DatabaseConnectionOptions Options() => RelationalRewriteTests.Options();
    private static AnalysisMetadataSnapshotReader Snapshot(string resolvedSchema) => new(Options(), new Dictionary<DatabaseTableReference, DatabaseTableMetadata?>
    {
        [new(null, "customers")] = RelationalRewriteTests.Table("customers", schema: resolvedSchema),
        [new(null, "orders")] = RelationalRewriteTests.Table("orders", schema: resolvedSchema)
    });
    private sealed class UnusedExplain : IDatabaseExplainService
    {
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Az előellenőrzés nem futtathat lekérdezést.");
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) =>
            GetEstimatedPlanAsync(options, password, sql, cancellationToken);
    }
}
