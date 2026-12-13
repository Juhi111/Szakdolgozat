using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.Controls;

/// <summary>Másolható teljes rutindefiníció a módosított SQL-részek jelölésével.</summary>
public sealed class RoutineDefinitionView : RichTextBox
{
    public static readonly DependencyProperty OriginalSqlProperty = DependencyProperty.Register(nameof(OriginalSql), typeof(string), typeof(RoutineDefinitionView), new PropertyMetadata("", Changed));
    public static readonly DependencyProperty SuggestedSqlProperty = DependencyProperty.Register(nameof(SuggestedSql), typeof(string), typeof(RoutineDefinitionView), new PropertyMetadata("", Changed));
    public string OriginalSql { get => (string)GetValue(OriginalSqlProperty); set => SetValue(OriginalSqlProperty, value); }
    public string SuggestedSql { get => (string)GetValue(SuggestedSqlProperty); set => SetValue(SuggestedSqlProperty, value); }
    public string DisplayText { get; private set; } = "";
    public RoutineDefinitionView()
    {
        IsReadOnly = true;
        IsUndoEnabled = false;
        FontFamily = new FontFamily("Consolas");
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
    }
    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((RoutineDefinitionView)sender).Refresh();
    private void Refresh()
    {
        var display = RoutineDefinitionHighlight.Create(OriginalSql, SuggestedSql);
        DisplayText = display.Text;
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        int end = 0;
        foreach (var change in display.Changes)
        {
            if (change.Start > end) paragraph.Inlines.Add(new Run(display.Text[end..change.Start]));
            paragraph.Inlines.Add(new Run(display.Text.Substring(change.Start, change.Length))
            {
                Background = new SolidColorBrush(Color.FromRgb(207, 235, 213)),
                Foreground = new SolidColorBrush(Color.FromRgb(21, 64, 34)),
                ToolTip = "Módosított SQL-rész"
            });
            end = change.Start + change.Length;
        }
        if (end < display.Text.Length) paragraph.Inlines.Add(new Run(display.Text[end..]));
        Document = new FlowDocument(paragraph) { PagePadding = new Thickness(0) };
    }
}
