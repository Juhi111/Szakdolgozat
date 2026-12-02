using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class RewriteStepMeasurementTests
{
    private static readonly DatabaseConnectionOptions Options = new() { Host = "localhost", Database = "test", Schema = "lab", Username = "reader" };
    private static SqlRewriteSuggestion Suggestion() => new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined("SELECT x FROM lab.t WHERE x IN (1, 1) AND y IN (2)")!;
    private static CombinedAnalysisResult Original(SqlRewriteSuggestion suggestion) => new(new(new()
    {
        StatementIndex = 1
    },
        new(1, new())
        {
            Origin = new()
            {
                Source = PlanSourceKind.Database,
                SqlText = suggestion.OriginalSql,
                StatementIndex = 1,
                Host = Options.Host,
                Port = Options.Port,
                Database = Options.Database,
                Schema = Options.Schema,
                Username = Options.Username
            }
        }), [], []);
    private static SqlRewriteComparisonService Service(FakeExecution execution) => new(new PostgreSqlExplainService(), new([]), new([]), executionService: execution);

    [Fact]
    public async Task Steps_AreMeasuredAgainstTheirPredecessor()
    {
        var suggestion = Suggestion();
        var execution = new FakeExecution();
        var reports = await Service(execution).MeasureStepsAsync(Original(suggestion), suggestion, Options, "");
        Assert.True(reports.Count >= 2);
        Assert.Equal(suggestion.AppliedSteps.Count, execution.Calls.Count);
        for (int i = 0; i < reports.Count; i++)
        {
            Assert.Equal(suggestion.AppliedSteps[i].OriginalSql, execution.Calls[i].Before);
            Assert.Equal(suggestion.AppliedSteps[i].SuggestedSql, execution.Calls[i].After);
            Assert.Equal(i + 1, reports[i].Index);
        }
    }

    [Fact]
    public async Task TamperedChain_DoesNotRunAnything()
    {
        var suggestion = Suggestion();
        suggestion = suggestion with
        {
            SuggestedSql = "SELECT 999"
        };
        var execution = new FakeExecution();
        await Assert.ThrowsAsync<RewriteMetadataException>(() => Service(execution).MeasureStepsAsync(Original(suggestion), suggestion, Options, ""));
        Assert.Empty(execution.Calls);
    }

    [Fact]
    public async Task Cancellation_DoesNotPublishPartialReport()
    {
        var suggestion = Suggestion();
        using var cancellation = new CancellationTokenSource();
        var execution = new FakeExecution { Cancel = cancellation };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service(execution).MeasureStepsAsync(Original(suggestion), suggestion, Options, "", cancellation.Token));
        Assert.Single(execution.Calls);
    }

    [Fact]
    public async Task ExperimentalChoicesAreMeasuredInOrderAfterAutomaticSteps()
    {
        string sql = "SELECT DISTINCT x FROM lab.t WHERE x IN (1, 1) AND lower(email) LIKE '%gmail.com'";
        var automatic = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(sql)!;
        var suggestion = ExperimentalRewriteService.Create(sql, automatic, ["distinct", "case", "prefix"]);
        var execution = new FakeExecution();
        var reports = await Service(execution).MeasureStepsAsync(Original(suggestion), suggestion, Options, "");
        Assert.Equal(ExperimentalRewriteService.MeasurementSteps(automatic).Count + 3, reports.Count);
        Assert.Equal(sql, execution.Calls[0].Before);
        Assert.Equal(suggestion.SuggestedSql, execution.Calls[^1].After);
        for (int i = 1; i < execution.Calls.Count; i++)
            Assert.Equal(execution.Calls[i - 1].After, execution.Calls[i].Before);
    }

    [Fact]
    public async Task TamperedExperimentalVariantNeverRunsSteps()
    {
        var suggestion = ExperimentalRewriteService.Create("SELECT DISTINCT x FROM lab.t", null, ["distinct"]) with
        {
            SuggestedSql = "SELECT 1"
        };
        var execution = new FakeExecution();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(execution).MeasureStepsAsync(Original(suggestion), suggestion, Options, ""));
        Assert.Empty(execution.Calls);
    }

    private sealed class FakeExecution : IRewriteExecutionService
    {
        public List<(string Before, string After)> Calls { get; } = new();
        public CancellationTokenSource? Cancel
        {
            get; init;
        }
        public Task<RewriteExecutionReport> RunAsync(DatabaseConnectionOptions options, string password, string originalSql, string suggestedSql, CancellationToken cancellationToken = default)
        {
            Calls.Add((originalSql, suggestedSql));
            Cancel?.Cancel();
            return Task.FromResult(new RewriteExecutionReport(new(ResultCheckStatus.MatchingRows, ""), new([new(1, true, 10, 5), new(2, false, 11, 6), new(3, true, 12, 7)]), "", "", DateTimeOffset.UtcNow));
        }
    }
}
