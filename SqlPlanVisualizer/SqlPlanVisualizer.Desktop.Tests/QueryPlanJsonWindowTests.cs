using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class QueryPlanJsonWindowTests
{
    [Fact]
    public Task ExportButtonsFollowTheDisplayedRawPlanAvailability() => OnSta(() =>
    {
        var vm = new QueryPlansViewModel();
        var view = new QueryPlansView { DataContext = vm };
        var suggestedButton = (Button)view.FindName("SaveSuggestedJsonButton");
        var originalButton = (Button)view.FindName("SaveOriginalJsonButton");
        var toolbar = (StackPanel)view.FindName("JsonExportToolbar");
        Layout(view);
        Assert.False(suggestedButton.IsEnabled);
        Assert.False(originalButton.IsEnabled);
        Assert.Equal(Visibility.Collapsed, toolbar.Visibility);
        var plan = new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan" });
        var original = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, plan), [], []);
        var suggestion = new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" };
        vm.ShowComparison(new(original, suggestion, plan, [], []) { Execution = new(new(ResultCheckStatus.MatchingRows, "", 1, 1),
            new QueryBenchmark([new(1, true, 10, 2), new(2, false, 11, 3), new(3, true, 12, 4)]), "", "[{\"Plan\":{\"Node Type\":\"Seq Scan\"}}]", DateTimeOffset.UtcNow) });
        Layout(view);
        Assert.True(suggestedButton.IsEnabled);
        Assert.Equal(Visibility.Visible, toolbar.Visibility);
        Assert.True(suggestedButton.ActualHeight > 0);
        Assert.False(originalButton.IsEnabled);
        vm.Clear();
        Layout(view);
        Assert.False(suggestedButton.IsEnabled);
        Assert.Equal(Visibility.Collapsed, toolbar.Visibility);
    });

    private static void Layout(FrameworkElement element)
    {
        element.Measure(new Size(1240, 800));
        element.Arrange(new Rect(0, 0, 1240, 800));
        element.UpdateLayout();
        element.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        element.UpdateLayout();
    }
    private static Task OnSta(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { try { action(); completion.SetResult(); } catch (Exception ex) { completion.SetException(ex); } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
