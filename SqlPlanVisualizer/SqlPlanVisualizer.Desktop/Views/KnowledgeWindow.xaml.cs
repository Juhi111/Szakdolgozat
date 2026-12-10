using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class KnowledgeWindow : Window
{
    public KnowledgeViewModel ViewModel
    {
        get;
    }
    private readonly StackPanel _example = new();
    public KnowledgeWindow(string? articleId = null)
    {
        InitializeComponent();
        ViewModel = new(articleId);
        DataContext = ViewModel;
        ViewModel.PropertyChanged += Changed;
        Closed += (_, _) => ViewModel.PropertyChanged -= Changed;
        RenderArticle();
    }
    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViewModel.SelectedArticle))
        {
            RenderArticle();
            ArticleScroll.ScrollToTop();
        }
        if (e.PropertyName == nameof(ViewModel.SelectedExample))
            RenderExample();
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
    private static Border Card(UIElement content, string color = "#E4EBF0") => new()
    {
        Child = content,
        Background = Brush(color),
        BorderBrush = Brush("#DCE5ED"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(18),
        Margin = new Thickness(0, 0, 0, 14)
    };
    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Search = "";
        ViewModel.Category = "Minden téma";
    }
    private void RenderArticle()
    {
        ArticleContent.Children.Clear();
        // A példapanelt leválasztjuk, mielőtt másik cikkben újra felhasználjuk.
        if (_example.Parent is Border parent)
            parent.Child = null;
        var a = ViewModel.SelectedArticle;
        if (a is null)
        {
            ArticleContent.Children.Add(Card(Text("Nincs megjeleníthető cikk. Módosítsd a keresést vagy válassz más kategóriát.", 18)));
            return;
        }
        var intro = new StackPanel();
        intro.Children.Add(Text(a.Category, 12));
        intro.Children.Add(Text(a.Title, 25, true));
        intro.Children.Add(Text(a.Summary, 16));
        intro.Children.Add(Text("Amire figyelj: " + a.Risk, 13, true));
        intro.Children.Add(Text(a.Examples.Any(e => e.Visual is "plan" or "estimate")
            ? "Szemléltető, szerkesztett adatok • Nem valódi mérési eredmények • A váltás nem futtat SQL-t"
            : "PostgreSQL-lel ellenőrzött mintasorok • Nem a saját adatbázisod adatai • A váltás nem futtat SQL-t", 12));
        ArticleContent.Children.Add(Card(intro));
        var tabs = new TabControl { Margin = new Thickness(0, 0, 0, 14) };
        var examples = new StackPanel { Margin = new Thickness(12) };
        var background = new StackPanel { Margin = new Thickness(12) };
        var reading = new StackPanel { Margin = new Thickness(12) };
        tabs.Items.Add(new TabItem { Header = "Példák és eredmények", Content = examples });
        tabs.Items.Add(new TabItem { Header = "Értsd meg a hátterét", Content = background });
        tabs.Items.Add(new TabItem { Header = "Források", Content = reading });
        ArticleContent.Children.Add(tabs);
        if (a.Inputs.Length > 0)
        {
            var inputs = new System.Windows.Controls.Primitives.UniformGrid { Columns = Math.Min(2, a.Inputs.Length) };
            foreach (var input in a.Inputs)
            {
                var card = Card(Table(input));
                card.Margin = new Thickness(0, 0, 8, 14);
                inputs.Children.Add(card);
            }
            examples.Children.Add(new Expander { Header = "Milyen adatokból indulunk?", Content = inputs, IsExpanded = true, Margin = new Thickness(0, 0, 0, 12) });
        }
        var controls = new StackPanel();
        controls.Children.Add(Text("Próbáld végiggondolni: mit ad vissza a lekérdezés?", 19, true));
        var selector = new ComboBox { DisplayMemberPath = "Title", Padding = new Thickness(8), Margin = new Thickness(0, 6, 0, 12) };
        selector.SetBinding(ItemsControl.ItemsSourceProperty, "SelectedArticle.Examples");
        selector.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new System.Windows.Data.Binding("SelectedExample") { Mode = System.Windows.Data.BindingMode.TwoWay });
        System.Windows.Automation.AutomationProperties.SetName(selector, "Szemléltető példa");
        controls.Children.Add(selector);
        var nav = new WrapPanel();
        var prev = new Button { Content = "← Előző példa" };
        prev.SetBinding(IsEnabledProperty, "CanPrevious");
        prev.Click += (_, _) => ViewModel.Move(-1);
        var next = new Button { Content = "Következő példa →" };
        next.SetBinding(IsEnabledProperty, "CanNext");
        next.Click += (_, _) => ViewModel.Move(1);
        var steps = Text("");
        steps.SetBinding(TextBlock.TextProperty, "StepText");
        nav.Children.Add(prev);
        nav.Children.Add(next);
        nav.Children.Add(steps);
        controls.Children.Add(nav);
        examples.Children.Add(Card(controls, "#EAF3F7"));
        examples.Children.Add(Card(_example));
        RenderExample();
        foreach (var section in a.Sections)
        {
            var panel = new StackPanel();
            panel.Children.Add(Text(section.Title, 18, true));
            panel.Children.Add(Text(section.Text));
            background.Children.Add(Card(panel));
        }
        var sources = new StackPanel();
        sources.Children.Add(Text("Források — továbbolvasás", 18, true));
        foreach (var source in a.Sources)
        {
            var button = new Button { Content = new TextBlock { Text = source.Title + " ↗", TextWrapping = TextWrapping.Wrap }, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = source.Url };
            button.Click += (_, _) => OpenSource(source.Url);
            sources.Children.Add(button);
        }
        sources.Children.Add(Text("A hivatkozások a böngészőben nyílnak meg. A cikk és a példák internet nélkül is használhatók.", 12));
        reading.Children.Add(Card(sources));
    }
    private void RenderExample()
    {
        _example.Children.Clear();
        var e = ViewModel.SelectedExample;
        if (e is null)
            return;
        _example.Children.Add(Text(e.Title, 19, true));
        _example.Children.Add(Text(e.Visual is "estimate" or "plan" ? "Szemléltető terv- vagy helyzetrészlet — nem futtatható SQL" : "SQL — kijelölhető és másolható", 12, true));
        _example.Children.Add(new TextBox { Text = e.Sql, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 14, Padding = new Thickness(12), Background = Brush("#F0F4F8"), BorderThickness = new Thickness(0), Margin = new Thickness(0, 5, 0, 12) });
        _example.Children.Add(Text(e.Explanation, 15));
        if (e.Visual == "timeline")
            _example.Children.Add(Timeline(e.IncludesWholeDay));
        if (e.Visual == "estimate")
            _example.Children.Add(Estimate(e));
        if (e.Visual == "plan")
            _example.Children.Add(Metrics(e));
        if (e.Result.Columns.Length > 0)
        {
            _example.Children.Add(Table(e.Result));
            _example.Children.Add(Text("A sorok sorrendje szemléltető; ORDER BY nélkül nem garantált.", 12));
        }
        _example.Children.Add(Card(Text(e.Change, 14, true), "#EAF5F2"));
    }
    private static UIElement Table(KnowledgeTable table)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text(table.Title, 15, true));
        void Row(string[] values, string background, bool header)
        {
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = Math.Max(1, table.Columns.Length) };
            foreach (var value in values)
                grid.Children.Add(new Border { Background = Brush(background), BorderBrush = Brush("#DCE5ED"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 7, 10, 7), Child = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal } });
            panel.Children.Add(grid);
        }
        Row(table.Columns, "#EAF0F6", true);
        foreach (var row in table.Rows)
            Row(row.Values, row.Highlight ? "#DCF0E9" : "#E4EBF0", false);
        if (table.Rows.Length == 0)
            panel.Children.Add(Text("Nincs találat — 0 eredménysor.", 14, true));
        if (table.Rows.Any(r => r.Highlight))
            panel.Children.Add(Text("Zöld háttér: a példában kiemelt, megtartott sorok.", 12));
        panel.Margin = new Thickness(0, 0, 0, 14);
        return panel;
    }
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
