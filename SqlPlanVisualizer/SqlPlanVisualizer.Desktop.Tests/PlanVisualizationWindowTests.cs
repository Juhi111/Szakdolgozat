using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public class PlanVisualizationWindowTests
{
    [Fact]
    public void Window_RendersAndCollapsesWithoutExecutingSql()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var child = new PlanNode { NodeType = "Seq Scan", RelationName = "events" };
                var root = new PlanNode { NodeType = "Sort", Children = [child] };
                var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, root)), [], []);
                var window = new PlanVisualizationWindow(result, "SELECT * FROM events");
                window.Measure(new Size(1440, 900)); window.Arrange(new Rect(0, 0, 1440, 900));
                var canvas = (Canvas)window.FindName("GraphCanvas");
                Assert.Equal(2, canvas.Children.OfType<Border>().Count());
                var rootCard = canvas.Children.OfType<Border>().Last();
                var dock = (DockPanel)rootCard.Child;
                var toggle = dock.Children.OfType<Button>().First();
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Single(canvas.Children.OfType<Border>());
                Assert.Single(root.Children);
                window.Close();
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        if (error is not null) throw error;
    }
}
