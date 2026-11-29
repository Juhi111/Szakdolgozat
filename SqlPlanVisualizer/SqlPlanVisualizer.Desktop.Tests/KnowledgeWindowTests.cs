using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;
namespace SqlPlanVisualizer.Desktop.Tests;

public class KnowledgeWindowTests
{
    [Fact]
    public void SearchCategoryAndDeepLinkKeepSelectionCoherent()
    {
        var vm = new KnowledgeViewModel("timestamp-between");
        Assert.Equal("timestamp-between", vm.SelectedArticle!.Id);
        vm.Move(1); Assert.False(vm.CanNext); Assert.True(vm.CanPrevious);
        vm.Search = "ismeretlen123"; Assert.Empty(vm.Articles); Assert.Null(vm.SelectedArticle); Assert.Null(vm.SelectedExample);
        Assert.True(vm.OpenArticle("row-estimates")); Assert.Equal("", vm.Search); Assert.Equal("row-estimates", vm.SelectedArticle!.Id);
        vm.Category = "SQL jelentése"; Assert.Equal(2, vm.Articles.Count); Assert.Contains(vm.SelectedArticle, vm.Articles);
        Assert.False(vm.OpenArticle("missing"));
        vm.Search = "EJFEL"; Assert.Equal("timestamp-between", Assert.Single(vm.Articles).Id);
        vm.Move(-1); Assert.False(vm.CanPrevious);
    }
    [Fact]
    public void WindowRendersEveryExampleAndLinksWithoutDatabase()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            KnowledgeWindow? window = null;
            try
            {
                window = new KnowledgeWindow();
                window.Measure(new Size(1220, 850)); window.Arrange(new Rect(0, 0, 1220, 850)); window.UpdateLayout();
                foreach (var article in KnowledgeCatalog.Articles)
                {
                    Assert.True(window.ViewModel.OpenArticle(article.Id));
                    foreach (var example in article.Examples)
                    {
                        window.ViewModel.SelectedExample = example;
                        window.UpdateLayout();
                        var content = (StackPanel)window.FindName("ArticleContent");
                        Assert.Contains(Descendants(content).OfType<TextBox>(), t => t.Text == example.Sql && t.IsReadOnly);
                        Assert.Contains(Descendants(content).OfType<TextBlock>(), t => t.Text == example.Explanation);
                        if (example.Visual == "timeline") Assert.Equal(3, Descendants(content).OfType<System.Windows.Shapes.Ellipse>().Count());
                        if (example.Visual == "estimate") Assert.Contains(Descendants(content).OfType<TextBlock>(), t => t.Text.Contains("közös skálán"));
                    }
                    window.ViewModel.SelectedExample = article.Examples[0]; window.UpdateLayout();
                    SaveSnapshot(window, article.Id);
                }
                window.Width = 820; window.Measure(new Size(820, 580)); window.Arrange(new Rect(0, 0, 820, 580)); window.UpdateLayout();
                window.ViewModel.Search = "missing123"; window.UpdateLayout();
                Assert.Null(window.ViewModel.SelectedExample);
                Assert.True(window.ViewModel.OpenArticle("left-join-filter")); window.UpdateLayout();
                var link = new KnowledgeLinkButton { RuleId = "LEFT_JOIN_NULL_REJECTING_FILTER" };
                Assert.Equal(Visibility.Visible, link.Visibility);
                link.RuleId = "UNKNOWN"; Assert.Equal(Visibility.Collapsed, link.Visibility);
            }
            catch (Exception ex) { error = ex; }
            finally { window?.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        if (error is not null) throw error;
    }
    private static void SaveSnapshot(KnowledgeWindow window, string articleId)
    {
        string? workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        if (string.IsNullOrEmpty(workspace)) return;
        var root = (FrameworkElement)window.Content;
        var target = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(target));
        var directory = Path.Combine(workspace, "TestResults", "Windows", "knowledge"); Directory.CreateDirectory(directory);
        using var output = File.Create(Path.Combine(directory, articleId + ".png")); encoder.Save(output);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }
}
