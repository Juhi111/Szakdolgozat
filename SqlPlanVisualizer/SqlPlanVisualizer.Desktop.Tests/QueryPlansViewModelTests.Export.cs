using System.IO;
using System.Text;
using System.Text.Json;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class QueryPlanJsonExportTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "plan-json-export", Guid.NewGuid().ToString("N"));
    private const string OriginalJson = """[{"Plan":{"Node Type":"Seq Scan","Relation Name":"orders"},"Execution Time":10}]""";
    private const string SuggestedJson = """
        [
          {"Plan":{"Node Type":"Bitmap Heap Scan","Relation Name":"árvíztűrő","Unknown Future Field":{"nested":[1,"ő"]}},"Execution Time":2.5,"Settings":{"work_mem":"4MB"}}
        ]
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExportPreservesTheExactCapturedJsonIncludingUnicodeAndUnknownFields(bool suggested)
    {
        var vm = Ready();
        var comparison = vm.Comparison;
        var export = Assert.IsType<PlanJsonExport>(vm.PrepareJsonExport(suggested));
        string path = Path.Combine(_directory, export.DefaultFileName);
        Assert.True(await vm.SaveJsonAsync(export, path));
        string expected = suggested ? SuggestedJson : OriginalJson;
        Assert.Equal(expected, await File.ReadAllTextAsync(path));
        Assert.Equal(new UTF8Encoding(false).GetBytes(expected), await File.ReadAllBytesAsync(path));
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        Assert.Equal(JsonValueKind.Array, json.RootElement.ValueKind);
        Assert.Single(new PostgreSqlPlanService().ParsePlans(await File.ReadAllTextAsync(path)));
        if (suggested) Assert.Equal("ő", json.RootElement[0].GetProperty("Plan").GetProperty("Unknown Future Field").GetProperty("nested")[1].GetString());
        Assert.Same(comparison, vm.Comparison);
        Assert.Contains(export.DefaultFileName, vm.ExportStatus);
        Assert.True(vm.CanExportSuggestedJson);
    }

    [Fact]
    public async Task CancellingTheDialogOrSaveDoesNotOverwriteAnExistingFile()
    {
        var vm = Ready();
        var export = vm.PrepareJsonExport(true)!;
        Assert.False(await vm.SaveJsonAsync(export, null));
        Assert.Empty(Directory.GetFiles(_directory));
        string path = Path.Combine(_directory, "existing.json");
        await File.WriteAllTextAsync(path, "keep this");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.False(await vm.SaveJsonAsync(export, path, cancellation.Token));
        Assert.Equal("keep this", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(_directory));
        Assert.Contains("megszakadt", vm.ExportStatus);
        Assert.True(vm.CanExportSuggestedJson);
    }

    [Fact]
    public async Task ReplacingTheDisplayedComparisonRejectsAnOldSaveDialogSnapshot()
    {
        var vm = Ready();
        var export = vm.PrepareJsonExport(true)!;
        vm.ShowComparison(Comparison());
        string path = Path.Combine(_directory, "stale.json");
        Assert.False(await vm.SaveJsonAsync(export, path));
        Assert.False(File.Exists(path));
        Assert.Contains("közben megváltozott", vm.ExportStatus);
    }

    [Fact]
    public void ClearingOrOpeningAPlanWithoutRetainedJsonDisablesExport()
    {
        var vm = Ready();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Clear();
        Assert.False(vm.CanExportSuggestedJson);
        Assert.False(vm.CanExportOriginalJson);
        Assert.Null(vm.PrepareJsonExport(true));
        Assert.Contains(nameof(vm.CanExportSuggestedJson), changed);
        var comparison = Comparison();
        vm.ShowAnalysis(comparison.Original);
        Assert.False(vm.CanExportOriginalJson);
        vm.ShowHistory(comparison.Original, comparison with { Execution = comparison.Execution! with { OriginalPlanJson = "", SuggestedPlanJson = "" } });
        Assert.False(vm.CanExportSuggestedJson);
        Assert.False(vm.CanExportOriginalJson);
        Assert.Contains("nincs elmentett", vm.ExportHint);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("[{\"Other\":{}}]")]
    public async Task InvalidPlanJsonDoesNotCreateOrOverwriteAnExport(string json)
    {
        var vm = Ready();
        var comparison = Comparison();
        vm.ShowComparison(comparison with { Execution = comparison.Execution! with { SuggestedPlanJson = json } });
        string path = Path.Combine(_directory, "existing.json");
        await File.WriteAllTextAsync(path, "keep this");
        Assert.False(await vm.SaveJsonAsync(vm.PrepareJsonExport(true)!, path));
        Assert.Equal("keep this", await File.ReadAllTextAsync(path));
        Assert.Contains("nem olvasható", vm.ExportStatus);
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task FileErrorReportsFailureAndAllowsAnotherSave()
    {
        var vm = Ready();
        var export = vm.PrepareJsonExport(true)!;
        Assert.False(await vm.SaveJsonAsync(export, Path.Combine(_directory, "missing", "plan.json")));
        Assert.Contains("Nem sikerült", vm.ExportStatus);
        Assert.True(vm.CanExportSuggestedJson);
        Assert.True(await vm.SaveJsonAsync(export, Path.Combine(_directory, "plan.json")));
        Assert.Single(Directory.GetFiles(_directory));
    }

    private QueryPlansViewModel Ready()
    {
        Directory.CreateDirectory(_directory);
        var vm = new QueryPlansViewModel();
        vm.ShowComparison(Comparison());
        return vm;
    }
    private static SqlRewriteComparison Comparison()
    {
        var plan = new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan" });
        var original = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, plan), [], []);
        var suggestion = new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" };
        return new(original, suggestion, plan, [], [], new() { StatementIndex = 1 })
        {
            Execution = new(new(ResultCheckStatus.MatchingRows, "", 1, 1),
            new QueryBenchmark([new(1, true, 10, 2), new(2, false, 11, 3), new(3, true, 12, 4)]), OriginalJson, SuggestedJson, DateTimeOffset.UtcNow)
        };
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
