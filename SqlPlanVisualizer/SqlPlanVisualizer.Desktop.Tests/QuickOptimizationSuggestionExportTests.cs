using System.IO;
using System.Text;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class QuickOptimizationSuggestionExportTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "suggested-sql-export", Guid.NewGuid().ToString("N"));

    public QuickOptimizationSuggestionExportTests() => Directory.CreateDirectory(_directory);

    [Theory]
    [InlineData(false, "javasolt-sql.sql")]
    [InlineData(true, "opcionalis-sql.sql")]
    public async Task CardCommandSavesItsFormattedSqlAsUtf8WithoutRunningMeasurement(bool experimental, string defaultName)
    {
        string sql = "SELECT o.id, 'árvíztűrő tükörfúrógép' AS label FROM orders o WHERE o.ordered_at >= $1::date AND o.ordered_at < $1::date + 1";
        var suggestion = Suggestion(sql, experimental);
        string path = Path.Combine(_directory, "javaslat.sql");
        string? requestedName = null;
        int measurements = 0;
        var card = new QuickOptimizationSuggestionViewModel(suggestion, _ => { measurements++; return Task.CompletedTask; }, () => { },
            name => { requestedName = name; return path; });
        string previousMeasurementStatus = card.MeasurementStatus;

        await ExecuteAsync(card.SaveSqlCommand);

        string expected = SqlDisplayFormatter.Format(sql);
        Assert.Equal(defaultName, requestedName);
        Assert.Equal(expected, await File.ReadAllTextAsync(path));
        Assert.Equal(new UTF8Encoding(false).GetBytes(expected), await File.ReadAllBytesAsync(path));
        Assert.Contains(Environment.NewLine, expected);
        Assert.Contains("$1", expected);
        Assert.Same(suggestion, card.Suggestion);
        Assert.Equal(previousMeasurementStatus, card.MeasurementStatus);
        Assert.Null(card.Comparison);
        Assert.Equal(0, measurements);
        Assert.Contains("javaslat.sql", card.SqlSaveStatus);
        Assert.True(card.CanSaveSql);
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task DifferentCardsExportTheirOwnSqlRatherThanTheLatestSuggestion()
    {
        var first = Card("SELECT id FROM orders WHERE status = 'paid'");
        var second = Card("SELECT id FROM orders WHERE status = 'new'", true);
        string path = Path.Combine(_directory, "selected.sql");
        Assert.True(await second.SaveSqlAsync(path));
        Assert.Equal(SqlDisplayFormatter.Format(second.Suggestion.SuggestedSql), await File.ReadAllTextAsync(path));
        Assert.True(await first.SaveSqlAsync(path));
        Assert.Equal(SqlDisplayFormatter.Format(first.Suggestion.SuggestedSql), await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task CancelledDialogDoesNotCreateAFile()
    {
        var card = new QuickOptimizationSuggestionViewModel(Suggestion("SELECT 1"), _ => throw new InvalidOperationException(), () => { }, _ => null);
        await ExecuteAsync(card.SaveSqlCommand);
        Assert.Empty(Directory.GetFiles(_directory));
        Assert.Contains("megszakítva", card.SqlSaveStatus);
        Assert.True(card.CanSaveSql);
    }

    [Fact]
    public async Task CancelledWritePreservesAnExistingFileAndLeavesNoTemporaryFile()
    {
        var card = Card("SELECT 1");
        string path = Path.Combine(_directory, "existing.sql");
        await File.WriteAllTextAsync(path, "eredeti tartalom");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.False(await card.SaveSqlAsync(path, cancellation.Token));
        Assert.Equal("eredeti tartalom", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(_directory));
        Assert.Contains("megszakadt", card.SqlSaveStatus);
        Assert.True(card.CanSaveSql);
    }

    [Fact]
    public async Task FileErrorReportsFailureAndAllowsAnotherSave()
    {
        var card = Card("SELECT 1");
        Assert.False(await card.SaveSqlAsync(Path.Combine(_directory, "missing", "query.sql")));
        Assert.Contains("Nem sikerült", card.SqlSaveStatus);
        Assert.True(card.CanSaveSql);
        Assert.True(await card.SaveSqlAsync(Path.Combine(_directory, "query.sql")));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task DialogErrorIsVisibleWithoutRunningAnySql()
    {
        var card = new QuickOptimizationSuggestionViewModel(Suggestion("SELECT 1"), _ => throw new InvalidOperationException(), () => { },
            _ => throw new InvalidOperationException("A mentési ablak hibája"));
        await ExecuteAsync(card.SaveSqlCommand);
        Assert.Contains("mentési ablakot", card.SqlSaveStatus);
        Assert.True(card.CanSaveSql);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task EmptySuggestionCannotBeExported()
    {
        var card = Card(" ");
        Assert.False(card.CanSaveSql);
        Assert.False(await card.SaveSqlAsync(Path.Combine(_directory, "empty.sql")));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    private static QuickOptimizationSuggestionViewModel Card(string sql, bool experimental = false) =>
        new(Suggestion(sql, experimental), _ => throw new InvalidOperationException(), () => { });
    private static SqlRewriteSuggestion Suggestion(string sql, bool experimental = false) => new()
    {
        RuleId = "test", Title = "Javaslat", OriginalSql = "SELECT * FROM orders", SuggestedSql = sql,
        Explanation = "", Preconditions = "", IsExperimental = experimental
    };
    private static async Task ExecuteAsync(ICommand command)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(object? sender, EventArgs e) { if (command.CanExecute(null)) completion.TrySetResult(); }
        command.CanExecuteChanged += Changed;
        try { command.Execute(null); await completion.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { command.CanExecuteChanged -= Changed; }
    }
    public void Dispose() => Directory.Delete(_directory, true);
}
