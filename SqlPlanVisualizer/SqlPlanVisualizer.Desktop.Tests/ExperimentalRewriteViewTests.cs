using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class ExperimentalRewriteViewTests
{
    [Fact]
    public void ExperimentalPanelHasNoUnrelatedOptionsAndKeepsManualAdvice()
    {
        var finding = new SqlAnalysisFinding { RuleId = "LIMIT_WITHOUT_ORDER", Title = "Sorrend", Recommendation = "Válassz rendezést." };
        var vm = new ExperimentalRewriteViewModel("SELECT id FROM customers LIMIT 10", null, _ => throw new Exception("Must not publish"), [finding]);
        Assert.Empty(vm.Options);
        Assert.False(vm.HasOptions);
        Assert.Same(finding, Assert.Single(vm.AdviceOnly));
        vm.Create();
        Assert.Contains("Válassz", vm.Status);
    }

    [Fact]
    public Task OptionalChoiceAndColumnInputBindingsCreateOnlyTheSelectedPreview() => OnSta(() =>
    {
        SqlRewriteSuggestion? created = null;
        var vm = new ExperimentalRewriteViewModel("SELECT DISTINCT * FROM customers WHERE name LIKE '%adam%'", null, suggestion => created = suggestion);
        var view = new ExperimentalRewriteView { DataContext = vm };
        Layout(view);
        var choices = Descendants(view).OfType<CheckBox>().ToArray();
        Assert.Equal(vm.Options.Count, choices.Length);
        Assert.All(choices, check => Assert.False(check.IsChecked));
        var columnsChoice = choices.Single(check => Equals(check.Content, "SELECT * cseréje oszlopokra"));
        columnsChoice.IsChecked = true;
        Assert.True(vm.Options.Single(option => option.NeedsColumns).IsSelected);
        var columnsInput = Assert.Single(Descendants(view).OfType<TextBox>().Where(text => !text.IsReadOnly && text.DataContext is ExperimentalOptionViewModel { NeedsColumns: true }));
        columnsInput.Text = "id, name";
        Assert.Equal("id, name", vm.Options.Single(option => option.NeedsColumns).Columns);
        var create = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, vm.CreateCommand));
        Assert.Equal(Visibility.Visible, create.Visibility);
        create.Command.Execute(null);
        Assert.NotNull(created);
        Assert.True(created.IsExperimental);
        Assert.Contains("SELECT DISTINCT id, name", created.SuggestedSql);
        Assert.Contains("'%adam%'", created.SuggestedSql);
        Assert.Equal(new[] { "columns" }, created.ExperimentalChoices);
    });

    [Fact]
    public Task NestedWildcardAdviceRemainsVisibleWithoutAnUnsupportedChoice() => OnSta(() =>
    {
        SqlRewriteSuggestion? created = null;
        var vm = new ExperimentalRewriteViewModel("WITH c AS (SELECT * FROM customers) SELECT c.id FROM c", null, suggestion => created = suggestion);
        var view = new ExperimentalRewriteView { DataContext = vm };
        Layout(view);
        Assert.True(vm.HasWildcardAdvice);
        Assert.False(vm.HasOptions);
        Assert.Contains(Descendants(view).OfType<TextBlock>(), text => text.Text == vm.WildcardAdvice && text.Visibility == Visibility.Visible);
        Assert.DoesNotContain(Descendants(view).OfType<CheckBox>(), check => Equals(check.Content, "SELECT * cseréje oszlopokra"));
        Assert.Null(created);
    });

    private static void Layout(FrameworkElement element)
    {
        element.Measure(new Size(1000, 1000));
        element.Arrange(new Rect(0, 0, 1000, 1000));
        element.UpdateLayout();
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        element.UpdateLayout();
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var next in Descendants(child)) yield return next;
        }
    }
    private static Task OnSta(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
