using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Desktop.Services;
namespace SqlPlanVisualizer.Desktop.Controls;

/// <summary>Szabályazonosítóból helyi tudástári hivatkozást képez, és hiányzó cikk esetén elrejti a gombot.</summary>
public sealed class KnowledgeLinkButton : Button
{
    public static readonly DependencyProperty RuleIdProperty = DependencyProperty.Register(nameof(RuleId), typeof(string), typeof(KnowledgeLinkButton),
        new PropertyMetadata(null, (d, _) => ((KnowledgeLinkButton)d).UpdateLink()));
    public string? RuleId
    {
        get => (string?)GetValue(RuleIdProperty); set => SetValue(RuleIdProperty, value);
    }
    public KnowledgeLinkButton()
    {
        Content = "Magyarázat és példa ↗";
        HorizontalAlignment = HorizontalAlignment.Left;
        Padding = new Thickness(10, 6, 10, 6);
        Margin = new Thickness(0, 8, 0, 5);
        UpdateLink();
    }
    /// <summary>A szabályhoz tartozó helyi cikk elérhetősége alapján állítja a gomb láthatóságát.</summary>
    private void UpdateLink()
    {
        var article = KnowledgeCatalog.ForRule(RuleId);
        Visibility = article is null ? Visibility.Collapsed : Visibility.Visible;
        ToolTip = article?.Title;
    }
    /// <summary>A szabály részletes magyarázatát a közösen kezelt tudástárablakban nyitja meg.</summary>
    protected override void OnClick()
    {
        base.OnClick();
        if (KnowledgeCatalog.ForRule(RuleId) is { } article)
            KnowledgeWindowService.Open(Window.GetWindow(this), article.Id);
    }
}
