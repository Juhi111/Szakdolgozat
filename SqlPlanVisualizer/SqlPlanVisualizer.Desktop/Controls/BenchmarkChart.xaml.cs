using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Desktop.Controls;

public partial class BenchmarkChart : UserControl
{
    public static readonly DependencyProperty BenchmarkProperty = DependencyProperty.Register(nameof(Benchmark), typeof(QueryBenchmark), typeof(BenchmarkChart), new PropertyMetadata(null, (d, _) => ((BenchmarkChart)d).Draw()));
    public QueryBenchmark? Benchmark
    {
        get => (QueryBenchmark?)GetValue(BenchmarkProperty); set => SetValue(BenchmarkProperty, value);
    }
    public static readonly DependencyProperty BeforeLabelProperty = DependencyProperty.Register(nameof(BeforeLabel), typeof(string), typeof(BenchmarkChart), new PropertyMetadata("Eredeti", (d, _) => ((BenchmarkChart)d).Draw()));
    public string BeforeLabel
    {
        get => (string)GetValue(BeforeLabelProperty); set => SetValue(BeforeLabelProperty, value);
    }
    public BenchmarkChart()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Draw();
        Loaded += (_, _) => Draw();
    }
    private void Draw()
    {
        if (Plot is null)
            return;
        Plot.Children.Clear();
        if (Benchmark is not { } data)
        {
            Caption.Text = "Még nincs ismételt mérés. A becsült terv költségéből nem rajzolunk futásidőt.";
            Plot.Height = 0;
            return;
        }
        Plot.Height = 150;
        var hu = CultureInfo.GetCultureInfo("hu-HU");
        Caption.Text = $"{data.Samples.Count} mérési pár; abszolút mediánkülönbség: {Math.Abs(data.OriginalMedian - data.SuggestedMedian).ToString("N3", hu)} ms. Az eredményellenőrzés és az értékelés feljebb olvasható.";
        double maximum = data.Samples.Max(s => Math.Max(s.OriginalMilliseconds, s.SuggestedMilliseconds));
        double width = Math.Max(1, Plot.ActualWidth - 16);
        double X(double value) => maximum > 0 ? value / maximum * width : 0;
        void Label(string text, double y)
        {
            var label = new TextBlock { Text = text, Foreground = Brushes.DarkSlateGray };
            Canvas.SetTop(label, y);
            Plot.Children.Add(label);
        }
        void Row(string title, double median, IEnumerable<double> values, double y, Brush brush)
        {
            Label($"{title}: {median.ToString("N3", hu)} ms", y);
            var bar = new Rectangle { Width = X(median), Height = 15, Fill = brush, Opacity = .55 };
            Canvas.SetTop(bar, y + 23);
            Plot.Children.Add(bar);
            int i = 0;
            foreach (double value in values)
            {
                var dot = new Ellipse { Width = 6, Height = 6, Fill = brush, ToolTip = $"{++i}. kör: {value.ToString("N3", hu)} ms" };
                Canvas.SetLeft(dot, Math.Max(0, X(value) - 3));
                Canvas.SetTop(dot, y + 43 + (i % 2) * 4);
                Plot.Children.Add(dot);
            }
        }
        Row(BeforeLabel, data.OriginalMedian, data.Samples.Select(s => s.OriginalMilliseconds), 0, Brushes.SteelBlue);
        Row("Javasolt", data.SuggestedMedian, data.Samples.Select(s => s.SuggestedMilliseconds), 70, Brushes.Teal);
        Label($"Skála: 0 – {maximum.ToString("N3", hu)} ms", 132);
    }
}
