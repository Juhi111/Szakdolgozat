using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.Controls;

/// <summary>Másolható teljes rutindefiníció a módosított SELECT-ek jelölésével.</summary>
public sealed class RoutineDefinitionView : RichTextBox
{
    public static readonly DependencyProperty DisplayProperty = DependencyProperty.Register(nameof(Display), typeof(RoutineDefinitionDisplay), typeof(RoutineDefinitionView), new PropertyMetadata(null, Changed));
    public RoutineDefinitionDisplay? Display { get => (RoutineDefinitionDisplay?)GetValue(DisplayProperty); set => SetValue(DisplayProperty, value); }
    public string DisplayText { get; private set; } = "";
    /// <summary>Másolható, csak olvasható SQL-nézetet állít be vízszintes és függőleges görgetéssel.</summary>
    public RoutineDefinitionView()
    {
        IsReadOnly = true;
        IsUndoEnabled = false;
        FontFamily = new FontFamily("Consolas");
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
    }
    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((RoutineDefinitionView)sender).Refresh();
    /// <summary>A teljes definíciót másolható dokumentummá alakítja, a megadott változási szakaszokat zölddel jelölve.</summary>
    private void Refresh()
    {
        var display = Display ?? new RoutineDefinitionDisplay("", []);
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
                ToolTip = "Módosított SELECT"
            });
            end = change.Start + change.Length;
        }
        if (end < display.Text.Length) paragraph.Inlines.Add(new Run(display.Text[end..]));
        Document = new FlowDocument(paragraph) { PagePadding = new Thickness(0) };
    }
}
