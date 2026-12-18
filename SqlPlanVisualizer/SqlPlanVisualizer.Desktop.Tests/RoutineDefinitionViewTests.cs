using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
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
        var view = new RoutineDefinitionView { Display = RoutineDefinitionHighlight.Create(original, suggested) };
        Assert.True(view.IsReadOnly);
        Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(suggested), view.DisplayText);
        var runs = Assert.Single(view.Document.Blocks.OfType<Paragraph>()).Inlines.OfType<Run>().ToArray();
        Assert.Equal(view.DisplayText, string.Concat(runs.Select(r => r.Text)));
        var changed = Assert.Single(runs.Where(run => run.ReadLocalValue(TextElement.BackgroundProperty) != DependencyProperty.UnsetValue));
        Assert.Equal("SELECT 1", changed.Text);
        Assert.Equal("Módosított SELECT", changed.ToolTip);
        view.SelectAll();
        Assert.Equal(Normalize(view.DisplayText), Normalize(view.Selection.Text));
    });

    [Fact]
    public Task ReplacingAndClearingTheDefinitionRemovesPreviousHighlights() => OnSta(() =>
    {
        const string original = "CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE sql AS $$SELECT 1$$";
        var view = new RoutineDefinitionView
        {
            Display = RoutineDefinitionHighlight.Create(original, "CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE sql AS $$SELECT 2$$")
        };
        view.Display = RoutineDefinitionHighlight.Create(original, original);
        Assert.All(Assert.Single(view.Document.Blocks.OfType<Paragraph>()).Inlines.OfType<Run>(),
            run => Assert.Equal(DependencyProperty.UnsetValue, run.ReadLocalValue(TextElement.BackgroundProperty)));
        view.Display = null;
        Assert.Empty(view.DisplayText);
        Assert.Empty(Assert.Single(view.Document.Blocks.OfType<Paragraph>()).Inlines);
    });

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
}
