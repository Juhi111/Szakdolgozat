using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using SqlPlanVisualizer.Core.Knowledge;

namespace SqlPlanVisualizer.Desktop.Controls;

public sealed class KnowledgeArticleEventArgs(RoutedEvent routedEvent, string articleId) : RoutedEventArgs(routedEvent)
{
    public string ArticleId { get; } = articleId;
}

/// <summary>Csak helyi tudástári hivatkozásokat jelenít meg; nem futtat HTML-t és nem nyit hálózati címet.</summary>
public sealed class KnowledgeTextBlock : TextBlock
{
    public static readonly DependencyProperty MarkupProperty = DependencyProperty.Register(nameof(Markup), typeof(string), typeof(KnowledgeTextBlock), new PropertyMetadata("", Changed));
    public static readonly RoutedEvent ArticleRequestedEvent = EventManager.RegisterRoutedEvent(nameof(ArticleRequested), RoutingStrategy.Bubble, typeof(EventHandler<KnowledgeArticleEventArgs>), typeof(KnowledgeTextBlock));
    public string Markup { get => (string)GetValue(MarkupProperty); set => SetValue(MarkupProperty, value); }
    public event EventHandler<KnowledgeArticleEventArgs> ArticleRequested { add => AddHandler(ArticleRequestedEvent, value); remove => RemoveHandler(ArticleRequestedEvent, value); }
    public KnowledgeTextBlock() => TextWrapping = TextWrapping.Wrap;
    /// <summary>A helyi szövegjelölésből szövegrészeket és ellenőrzött cikkhivatkozásokat készít.</summary>
    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var block = (KnowledgeTextBlock)sender;
        block.Inlines.Clear();
        foreach (var part in SqlKnowledgeText.Parse(e.NewValue as string))
        {
            if (part.ArticleId is { } id && SqlKnowledgeCatalog.Find(id) is { } article)
            {
                var link = new Hyperlink(new Run(part.Text)) { ToolTip = article.Title };
                link.Click += (_, _) => block.RaiseEvent(new KnowledgeArticleEventArgs(ArticleRequestedEvent, id));
                block.Inlines.Add(link);
            }
            else block.Inlines.Add(new Run(part.Text));
        }
    }
}
