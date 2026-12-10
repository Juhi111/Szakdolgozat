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
        vm.Move(1);
        Assert.False(vm.CanNext);
        Assert.True(vm.CanPrevious);
        vm.Search = "ismeretlen123";
        Assert.Empty(vm.Articles);
        Assert.Null(vm.SelectedArticle);
        Assert.Null(vm.SelectedExample);
        Assert.True(vm.OpenArticle("row-estimates"));
        Assert.Equal("", vm.Search);
        Assert.Equal("row-estimates", vm.SelectedArticle!.Id);
        vm.Category = "SQL jelentése";
        Assert.Equal(KnowledgeCatalog.Articles.Count(a => a.Category == "SQL jelentése"), vm.Articles.Count);
        Assert.Contains(vm.SelectedArticle, vm.Articles);
        Assert.False(vm.OpenArticle("missing"));
        vm.Search = "EJFEL";
        Assert.Equal("timestamp-between", Assert.Single(vm.Articles).Id);
        vm.Move(-1);
        Assert.False(vm.CanPrevious);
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
                Layout(window);
                var list = (ListBox)window.FindName("ArticleList");
                var longTitle = Descendants(list).OfType<TextBlock>().First(t => t.Text == KnowledgeCatalog.Articles[0].Title);
                Assert.Equal(TextWrapping.Wrap, longTitle.TextWrapping);
                Assert.True(longTitle.ActualHeight > longTitle.FontSize * 1.5, "Long sidebar titles must wrap instead of being clipped.");
                foreach (var article in KnowledgeCatalog.Articles)
                {
                    Assert.True(window.ViewModel.OpenArticle(article.Id));
                    foreach (var example in article.Examples)
                    {
                        window.ViewModel.SelectedExample = example;
                        Layout(window);
                        var content = (StackPanel)window.FindName("ArticleContent");
                        Assert.Contains(Descendants(content).OfType<TextBox>(), t => t.Text == example.Sql && t.IsReadOnly);
                        Assert.Contains(Descendants(content).OfType<TextBlock>(), t => t.Text == example.Explanation);
                        if (example.Visual == "timeline")
                            Assert.Equal(3, Descendants(content).OfType<Canvas>().SelectMany(Descendants).OfType<System.Windows.Shapes.Ellipse>().Count());
                        if (example.Visual == "plan")
                        {
                            Assert.Contains(Descendants(content).OfType<TextBlock>(), t => t.Text == example.MetricTitle);
                            Assert.Contains(Descendants(content).OfType<TextBlock>(), t => t.Text.Contains("nem mért gyorsulást"));
                        }
                        if (example.Visual == "estimate")
                            Assert.Contains(Descendants(content).OfType<TextBlock>(), t => t.Text.Contains("közös skálán"));
                    }
                    window.ViewModel.SelectedExample = article.Examples[0];
                    Layout(window);
                    SaveSnapshot(window, article.Id);
                    if (article.Examples.Any(e => e.Visual == "plan"))
                    {
                        ((ScrollViewer)window.FindName("ArticleScroll")).ScrollToVerticalOffset(400);
                        Layout(window);
                        SaveSnapshot(window, article.Id + "-chart");
                    }
                }
                var articleContent = (StackPanel)window.FindName("ArticleContent");
                var tabs = Descendants(articleContent).OfType<TabControl>().Single();
                Assert.Equal(3, tabs.Items.Count);
                tabs.SelectedIndex = 1;
                Layout(window);
                Assert.Contains(Descendants(articleContent).OfType<TextBlock>(), t => t.Text == window.ViewModel.SelectedArticle!.Sections[0].Text);
                tabs.SelectedIndex = 2;
                Layout(window);
                Assert.Contains(Descendants(articleContent).OfType<Button>(), b => b.ToolTip is string url && url.StartsWith("https://"));
                SaveSnapshot(window, "knowledge-sources");
                Layout(window, 820, 580);
                window.ViewModel.Search = "missing123";
                Layout(window);
                Assert.Null(window.ViewModel.SelectedExample);
                Assert.True(window.ViewModel.OpenArticle("left-join-filter"));
                Layout(window);
                var link = new KnowledgeLinkButton { RuleId = "LEFT_JOIN_NULL_REJECTING_FILTER" };
                Assert.Equal(Visibility.Visible, link.Visibility);
                link.RuleId = "UNKNOWN";
                Assert.Equal(Visibility.Collapsed, link.Visibility);
            }
            catch (Exception ex) { error = ex; }
            finally { window?.Close(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)));
        if (error is not null)
            throw error;
    }
    private static void Layout(KnowledgeWindow window, double width = 1220, double height = 850)
    {
        // A még meg nem jelenített ablaknak nincs HWND-je és kliensmérete. A tartalmat külön rendezzük el,
        // hogy a képek és a méretellenőrzések valódi vezérlőket vizsgáljanak.
        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
    }
    private static void SaveSnapshot(KnowledgeWindow window, string articleId)
    {
        string? workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        if (string.IsNullOrEmpty(workspace))
            return;
        var root = (FrameworkElement)window.Content;
        var target = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        var directory = Path.Combine(workspace, "TestResults", "Windows", "knowledge");
        Directory.CreateDirectory(directory);
        using var output = File.Create(Path.Combine(directory, articleId + ".png"));
        encoder.Save(output);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var item in Descendants(child))
                yield return item;
        }
    }
}
