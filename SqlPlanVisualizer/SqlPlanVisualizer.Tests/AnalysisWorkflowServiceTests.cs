using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class AnalysisWorkflowServiceTests
{
    private static AnalysisWorkflowService Create() => new(new SqlAnalysisService([]), new PlanAnalysisService([]), new CombinedAnalysisService([]), new NoMetadata());

    [Fact]
    public async Task LocalSqlAndPlanPreparation_DoesNotRequireDatabase()
    {
        var service = Create();
        var sql = await service.AnalyzeSqlAsync("SELECT 1; SELECT 2;");
        Assert.True(sql.Summary.IsSuccess);
        Assert.Equal(2, sql.Summary.Statements.Count);
        var plans = service.ParsePlans("""[{"Plan":{"Node Type":"Result","Plan Rows":1}}]""");
        Assert.Equal("Result", Assert.Single(plans).Root.NodeType);
        Assert.Empty(await service.AnalyzePlansAsync(plans));
    }

    [Fact]
    public async Task InvalidSql_ReturnsParseFailureWithoutFindings()
    {
        var result = await Create().AnalyzeSqlAsync("SELECT FROM;");
        Assert.False(result.Summary.IsSuccess);
        Assert.Empty(result.Findings);
    }

    [Fact]
    public async Task CancelledPreparation_DoesNotProduceResults()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().AnalyzeSqlAsync("SELECT 1", cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().AnalyzePlansAsync([], cancellation.Token));
    }

    [Fact]
    public void Combine_KeepsOnlySelectedStatementAndPlanFindings()
    {
        var node = new PlanNode { NodeType = "Result" };
        var pair = new StatementPlanPair(new SqlStatementSummary { StatementIndex = 2 }, new ExecutionPlan(1, node));
        var selected = new SqlAnalysisFinding { StatementIndex = 2 };
        var result = Create().Combine(pair, [new() { StatementIndex = 1 }, selected], [new(node) { PlanIndex = 2 }]);
        Assert.Same(selected, Assert.Single(result.SqlFindings));
        Assert.Empty(result.PlanFindings);
    }

    private sealed class NoMetadata : IDatabaseIndexMetadataService
    {
        public Task<DatabaseTableMetadata?> GetTableAsync(DatabaseConnectionOptions options, string password, DatabaseTableReference table, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Local analysis must not request metadata.");
    }
}
