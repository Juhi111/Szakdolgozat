using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class SqlKnowledgeViewTests
{
    [Fact]
    public Task TopicsAreGroupedAndSelectedArticlesRenderTheirExpandedSections() => OnSta(() =>
    {
        var vm = new SqlKnowledgeViewModel();
        var view = new SqlKnowledgeView { DataContext = vm };
        Layout(view);
        var list = Assert.IsType<ListBox>(view.FindName("ArticleList"));
        var groups = list.Items.Groups.Cast<CollectionViewGroup>().ToArray();
        Assert.Equal(SqlKnowledgeCatalog.Categories, groups.Select(group => Assert.IsType<string>(group.Name)));
        Assert.All(groups, group => Assert.All(group.Items.Cast<SqlKnowledgeArticle>(), article => Assert.Equal(group.Name, article.Category)));
        Assert.Contains(Descendants(list).OfType<TextBlock>(), text => text.Text == SqlKnowledgeCatalog.Basics);
        SaveSnapshot(view, "knowledge-grouped-topics");

        vm.OpenArticle("btree");
        Layout(view);
        Assert.Same(vm.SelectedArticle, list.SelectedItem);
        var title = Assert.IsType<TextBlock>(view.FindName("ArticleTitle"));
        Assert.Equal(vm.SelectedArticle!.Title, title.Text);
        var sections = Assert.IsType<ItemsControl>(view.FindName("ArticleSections"));
        Assert.NotEmpty(sections.Items);
        Assert.Equal(vm.SelectedArticle.Sections, sections.Items.Cast<KnowledgeSection>());
        foreach (var section in vm.SelectedArticle.Sections)
        {
            Assert.Contains(Descendants(sections).OfType<TextBlock>(), text => text.Text == section.Title);
            Assert.Contains(Descendants(sections).OfType<KnowledgeTextBlock>(), text => text.Markup == section.Text);
        }
        SaveSnapshot(view, "knowledge-basic-topic");
        Layout(view, 900, 650);
        Assert.True(title.ActualWidth > 200);
        Assert.True(Assert.IsType<ScrollViewer>(view.FindName("ArticleScroll")).ViewportWidth > 300);
        SaveSnapshot(view, "knowledge-basic-topic-compact", 900, 650);
        vm.OpenArticle("database-system");
        Layout(view);
        SaveSnapshot(view, "knowledge-database-basics");
        vm.OpenArticle("explain-node-bitmap-heap-scan");
        vm.Category = SqlKnowledgeCatalog.ExplainNodes;
        Layout(view);
        Assert.Equal(SqlKnowledgeCatalog.ExplainNodes, vm.SelectedArticle!.Category);
        Assert.Same(vm.SelectedArticle, list.SelectedItem);
        SaveSnapshot(view, "knowledge-explain-node");
    });

    [Fact]
    public Task FilteringAndArticleLinksKeepGroupedSelectionAndEmptyStateCoherent() => OnSta(() =>
    {
        var vm = new SqlKnowledgeViewModel();
        var view = new SqlKnowledgeView { DataContext = vm };
        Layout(view);
        var list = Assert.IsType<ListBox>(view.FindName("ArticleList"));
        vm.Category = SqlKnowledgeCatalog.ExplainObservations;
        Layout(view);
        var group = Assert.Single(list.Items.Groups.Cast<CollectionViewGroup>());
        Assert.Equal(SqlKnowledgeCatalog.ExplainObservations, group.Name);
        var previous = vm.SelectedArticle;
        view.RaiseEvent(new KnowledgeArticleEventArgs(KnowledgeTextBlock.ArticleRequestedEvent, "btree"));
        Layout(view);
        Assert.Equal("btree", vm.SelectedArticle!.Id);
        Assert.Same(vm.SelectedArticle, list.SelectedItem);
        vm.Back();
        Layout(view);
        Assert.Same(previous, vm.SelectedArticle);
        Assert.Same(previous, list.SelectedItem);

        vm.Search = "nincsenilyen123";
        Layout(view);
        Assert.Empty(list.Items);
        Assert.Null(vm.SelectedArticle);
        Assert.Equal(Visibility.Collapsed, Assert.IsType<Border>(view.FindName("ArticleCard")).Visibility);
        Assert.Equal(Visibility.Visible, Assert.IsType<TextBlock>(view.FindName("EmptyMessage")).Visibility);
        Assert.True(vm.OpenRule("DATE_CAST_RANGE_REWRITE"));
        Layout(view);
        Assert.Equal(Visibility.Visible, Assert.IsType<Border>(view.FindName("ArticleCard")).Visibility);
        Assert.Equal(Visibility.Collapsed, Assert.IsType<TextBlock>(view.FindName("EmptyMessage")).Visibility);
        Assert.Equal(Visibility.Visible, Assert.IsType<StackPanel>(view.FindName("ExamplePanel")).Visibility);
        Assert.Same(vm.SelectedArticle, list.SelectedItem);
    });

    [Fact]
    public Task RuleClassificationPickersFilterAndExposeOfflineLimits() => OnSta(() =>
    {
        var vm = new SqlKnowledgeViewModel { Category = SqlKnowledgeCatalog.Rewrites };
        var view = new SqlKnowledgeView { DataContext = vm };
        Layout(view);
        var family = Assert.IsType<ComboBox>(view.FindName("RuleFamilyPicker"));
        var application = Assert.IsType<ComboBox>(view.FindName("RuleApplicationPicker"));
        var offline = Assert.IsType<CheckBox>(view.FindName("OfflineRewritesFilter"));
        var list = Assert.IsType<ListBox>(view.FindName("ArticleList"));
        family.SelectedItem = RuleCatalog.FamilyName(RuleFamily.Subqueries);
        application.SelectedItem = RuleCatalog.ApplicationName(RuleApplication.Conditional);
        Layout(view);
        Assert.Equal("NOT_IN_EXISTS_REWRITE", Assert.Single(Assert.IsType<SqlKnowledgeArticle>(Assert.Single(list.Items)).RuleIds));
        Assert.Contains(Descendants(view).OfType<TextBlock>(), text => text.Text.Contains("offline nem készül"));
        offline.IsChecked = true;
        Layout(view);
        Assert.Empty(list.Items);
        application.SelectedItem = SqlKnowledgeViewModel.AllApplications;
        Layout(view, 900, 650);
        Assert.Equal("COUNT_EXISTENCE_REWRITE", Assert.Single(Assert.IsType<SqlKnowledgeArticle>(Assert.Single(list.Items)).RuleIds));
        SaveSnapshot(view, "knowledge-rule-classification", 900, 650);
    });

    private static void Layout(FrameworkElement view, double width = 1260, double height = 800)
    {
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        view.UpdateLayout();
    }
    private static void SaveSnapshot(FrameworkElement view, string name, int width = 1260, int height = 800)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string directory = Path.Combine(workspace, "TestResults", "Windows", "knowledge");
        Directory.CreateDirectory(directory);
        using var output = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(output);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
    private static Task OnSta(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
