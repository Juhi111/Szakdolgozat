using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class SqlKnowledgeView : UserControl
{
    private SqlKnowledgeViewModel? ViewModel => DataContext as SqlKnowledgeViewModel;
    public SqlKnowledgeView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SqlKnowledgeViewModel old) old.PropertyChanged -= Changed;
            if (e.NewValue is SqlKnowledgeViewModel current) current.PropertyChanged += Changed;
            RenderState();
        };
        AddHandler(KnowledgeTextBlock.ArticleRequestedEvent, new EventHandler<KnowledgeArticleEventArgs>((_, e) => { if (ViewModel?.OpenArticle(e.ArticleId) == true) e.Handled = true; }));
        Loaded += (_, _) => { if (DataContext is null) DataContext = new SqlKnowledgeViewModel(); RenderState(); };
    }
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SqlKnowledgeViewModel.SelectedArticle))
        {
            RenderState(); ArticleScroll.ScrollToTop();
            if (ViewModel?.SelectedArticle is { } article) ArticleList.ScrollIntoView(article);
        }
    }
    private void RenderState()
    {
        var article = ViewModel?.SelectedArticle;
        ArticleCard.Visibility = article is null ? Visibility.Collapsed : Visibility.Visible;
        CautionPanel.Visibility = string.IsNullOrWhiteSpace(article?.Caution) ? Visibility.Collapsed : Visibility.Visible;
        ExamplePanel.Visibility = string.IsNullOrEmpty(article?.BeforeSql) ? Visibility.Collapsed : Visibility.Visible;
        DetailedButton.Visibility = article?.DetailedArticleId is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyMessage.Visibility = article is null ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Back_Click(object sender, RoutedEventArgs e) => ViewModel?.Back();
    private void Detailed_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.SelectedArticle?.DetailedArticleId is { } id) KnowledgeWindowService.Open(Window.GetWindow(this), id);
    }
}
