using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views;

/// <summary>A részletes tudástári példákhoz helyi szemléltető ábrákat és forráshivatkozásokat rajzol.</summary>
public partial class KnowledgeWindow : Window
{
    public KnowledgeViewModel ViewModel { get; }
    /// <summary>Saját nézetmodellhez köti a részletes tudástárablakot, és megnyitja a kért helyi cikket.</summary>
    public KnowledgeWindow(string? articleId = null)
    {
        InitializeComponent();
        ViewModel = new(articleId);
        DataContext = ViewModel;
        ViewModel.PropertyChanged += Changed;
        Closed += (_, _) => ViewModel.PropertyChanged -= Changed;
        RenderVisual();
    }
    /// <summary>Cikk- vagy példaváltáskor az ahhoz tartozó szemléltetést újrarajzolja.</summary>
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.SelectedArticle))
        {
            ArticleTabs.SelectedIndex = 0;
            ArticleScroll.ScrollToTop();
        }
        if (e.PropertyName == nameof(ViewModel.SelectedExample))
            RenderVisual();
    }
    private static SolidColorBrush Brush(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
    private static TextBlock Text(string text, double size = 14, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 5, 0, 9)
    };
    /// <summary>A keresési és kategóriaszűrőt együtt alaphelyzetbe állítja.</summary>
    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Search = "";
        ViewModel.Category = "Minden téma";
    }
    private void PreviousExample_Click(object sender, RoutedEventArgs e) => ViewModel.Move(-1);
    private void NextExample_Click(object sender, RoutedEventArgs e) => ViewModel.Move(1);
    private void Source_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: KnowledgeSource source }) OpenSource(source.Url);
    }
    /// <summary>A példa típusához választ helyi szemléltető ábrát; nem futtatja a példában szereplő SQL-t.</summary>
    private void RenderVisual()
    {
        ExampleVisual.Content = ViewModel.SelectedExample switch
        {
            { Visual: "timeline" } example => Timeline(example.IncludesWholeDay),
            { Visual: "estimate" } example => Estimate(example),
            { Visual: "plan" } example => Metrics(example),
            _ => null
        };
    }
    /// <summary>Egy nap teljes intervallumát vagy az éjfélre szűkített feltételt szemlélteti.</summary>
    private static UIElement Timeline(bool fullDay)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("Idővonal — január 31. kinagyítva", 16, true));
        var canvas = new Canvas { Width = 660, Height = 122, Background = Brushes.White };
        var track = new Rectangle { Width = 540, Height = 10, Fill = Brush(fullDay ? "#278875" : "#DCE5ED") };
        Canvas.SetLeft(track, 45);
        Canvas.SetTop(track, 35);
        canvas.Children.Add(track);
        double[] positions = [45, 315, 585];
        string[] labels = ["Jan. 31. 00:00", "Jan. 31. 12:00", "Febr. 1. 00:00"];
        for (int i = 0; i < 3; i++)
        {
            bool included = i == 0 || fullDay && i == 1;
            var dot = new Ellipse { Width = 18, Height = 18, Fill = included ? Brush("#278875") : Brushes.White, Stroke = Brush(included ? "#278875" : "#B65C30"), StrokeThickness = 3 };
            Canvas.SetLeft(dot, positions[i] - 9);
            Canvas.SetTop(dot, 31);
            canvas.Children.Add(dot);
            var label = Text(labels[i] + "\n" + (included ? "Belefér" : "Kimarad"), 12);
            label.Width = 110;
            Canvas.SetLeft(label, positions[i] - 45);
            Canvas.SetTop(label, 55);
            canvas.Children.Add(label);
        }
        panel.Children.Add(new Viewbox { Child = canvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
        panel.Children.Add(Text(fullDay ? "● Kezdő határ beleértve    ○ Következő nap kezdete kizárva" : "A keresés korábbi napjai nem látszanak; ebből a napból csak az éjfél fér bele.", 12));
        return panel;
    }
    /// <summary>A becsült és tényleges sorszám arányát egymáshoz skálázott sávokkal mutatja.</summary>
    private static UIElement Estimate(KnowledgeExample e)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("Kimeneti sorok / végrehajtás — közös skálán", 16, true));
        var max = Math.Max(1, Math.Max(e.EstimatedRows, e.ActualRows));
        void Bar(string label, double value, string color)
        {
            panel.Children.Add(Text($"{label}: {value:N0} sor", 14, true));
            var grid = new Grid { Height = 22, Background = Brush("#EDF1F5"), Margin = new Thickness(0, 0, 0, 12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(value / max, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - value / max, GridUnitType.Star) });
            grid.Children.Add(new Border { Background = Brush(color) });
            panel.Children.Add(grid);
        }
        Bar("Becsült", e.EstimatedRows, "#497CAC");
        Bar("Tényleges", e.ActualRows, "#278875");
        panel.Children.Add(Text($"Skála: 0–{max:N0} sor. Az apró sáv is valós érték; a számot mindig kiírjuk. Ezek nem időadatok.", 12));
        return panel;
    }
    /// <summary>A szerkesztett példa mérőszámait közös skálájú sávokkal szemlélteti.</summary>
    private static UIElement Metrics(KnowledgeExample e)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text(e.MetricTitle, 16, true));
        var maximum = Math.Max(1, e.Metrics.Max(m => m.Value));
        string[] colors = ["#497CAC", "#278875", "#A76820"];
        for (int i = 0; i < e.Metrics.Length; i++)
        {
            var metric = e.Metrics[i];
            panel.Children.Add(Text($"{metric.Label}: {metric.Value:#,0.###} {e.MetricUnit}", 14, true));
            var grid = new Grid { Height = 22, Background = Brush("#EDF1F5"), Margin = new Thickness(0, 0, 0, 12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(metric.Value / maximum, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - metric.Value / maximum, GridUnitType.Star) });
            grid.Children.Add(new Border { Background = Brush(colors[i % colors.Length]) });
            panel.Children.Add(grid);
        }
        panel.Children.Add(Text($"Skála: 0–{maximum:#,0.###} {e.MetricUnit}. Az értékeket mindig kiírjuk. A sávok szerkesztett példát szemléltetnek, nem mért gyorsulást; nem feltétlenül összeadhatók.", 12));
        return panel;
    }
    /// <summary>Csak HTTPS forráscímet nyit az alapértelmezett böngészővel, és jelzi a megnyitási hibát.</summary>
    private void OpenSource(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, "Nem sikerült megnyitni a böngészőt. A hivatkozás: " + url, "Forrás megnyitása", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
