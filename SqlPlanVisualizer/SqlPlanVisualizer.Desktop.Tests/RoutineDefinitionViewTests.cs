using System.Windows;
using System.Windows.Documents;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineDefinitionViewTests
{
    [Fact]
    public Task HighlightedDefinitionRemainsReadOnlyAndFullySelectable() => OnSta(() =>
    {
        const string original = "CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE sql AS $$SELECT 1 + 0$$";
        const string suggested = "CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE sql AS $$SELECT 1$$";
        var view = new RoutineDefinitionView { OriginalSql = original, SuggestedSql = suggested };
        Assert.True(view.IsReadOnly);
        Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(suggested), view.DisplayText);
        var runs = Assert.Single(view.Document.Blocks.OfType<Paragraph>()).Inlines.OfType<Run>().ToArray();
        Assert.Equal(view.DisplayText, string.Concat(runs.Select(r => r.Text)));
        var changed = Assert.Single(runs.Where(run => run.ReadLocalValue(TextElement.BackgroundProperty) != DependencyProperty.UnsetValue));
        Assert.Equal("SELECT 1", changed.Text);
        Assert.Equal("Módosított SELECT", changed.ToolTip);
        view.SelectAll();
        Assert.Equal(Normalize(view.DisplayText), Normalize(view.Selection.Text));
        Assert.Equal(original, view.OriginalSql);
        Assert.Equal(suggested, view.SuggestedSql);
    });

    [Fact]
    public Task ReplacingAndClearingTheDefinitionRemovesPreviousHighlights() => OnSta(() =>
    {
        const string original = "CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE sql AS $$SELECT 1$$";
        var view = new RoutineDefinitionView
        {
            OriginalSql = original,
            SuggestedSql = "CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE sql AS $$SELECT 2$$"
        };
        view.SuggestedSql = original;
        Assert.All(Assert.Single(view.Document.Blocks.OfType<Paragraph>()).Inlines.OfType<Run>(),
            run => Assert.Equal(DependencyProperty.UnsetValue, run.ReadLocalValue(TextElement.BackgroundProperty)));
        view.SuggestedSql = "";
        Assert.Empty(view.DisplayText);
        Assert.Empty(Assert.Single(view.Document.Blocks.OfType<Paragraph>()).Inlines);
    });

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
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
