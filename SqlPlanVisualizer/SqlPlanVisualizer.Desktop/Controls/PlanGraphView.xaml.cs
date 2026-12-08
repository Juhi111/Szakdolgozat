using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;

namespace SqlPlanVisualizer.Desktop.Controls;

/// <summary>Presentation-only graph: opening and selecting nodes never executes SQL.</summary>
public partial class PlanGraphView : UserControl
{
    public event EventHandler? NodeChosen;
    public event EventHandler? PlanChanged;
    private readonly HashSet<PlanNode> _comparisonNodes = new();
    public void FocusComparisonNodes(IEnumerable<PlanNode> nodes)
    {
        _comparisonNodes.Clear();
        foreach (var node in nodes)
            _comparisonNodes.Add(node);
        if (Result is null)
            return;
        bool Reveal(PlanNode node)
        {
            bool hasTarget = _comparisonNodes.Contains(node);
            foreach (var child in node.Children)
                if (Reveal(child))
                {
                    _collapsed.Remove(node);
                    hasTarget = true;
                }
            return hasTarget;
        }
        Reveal(Result.Pair.Plan.Root);
        if (_comparisonNodes.FirstOrDefault() is { } first)
            _selected = first;
        Draw();
        if (_graph.Nodes.FirstOrDefault(n => ReferenceEquals(n.Node, _selected)) is { } item && _comparisonNodes.Count > 0)
            Dispatcher.BeginInvoke(new Action(() => { GraphScroll.ScrollToHorizontalOffset(Math.Max(0, item.X * GraphScale.ScaleX - GraphScroll.ViewportWidth / 3)); GraphScroll.ScrollToVerticalOffset(Math.Max(0, item.Y * GraphScale.ScaleY - 40)); }));
    }
    private sealed record ViewState(PlanNode Selected, PlanNode[] Collapsed, double Zoom, double Horizontal, double Vertical);
    private readonly Dictionary<ExecutionPlan, ViewState> _viewStates = new(ReferenceEqualityComparer.Instance);
    private void SaveViewState()
    {
        if (_result is not null && _graph is not null)
            _viewStates[_result.Pair.Plan] = new(_selected, _collapsed.ToArray(), GraphScale.ScaleX, GraphScroll.HorizontalOffset, GraphScroll.VerticalOffset);
    }
    private CombinedAnalysisResult _result = null!;
    private readonly HashSet<PlanNode> _collapsed = new();
    private readonly Dictionary<PlanNode, Border> _cards = new();
    private PlanGraph _graph = null!;
    private PlanNode _selected = null!;
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static Brush Color(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    private static string Number(double? value) => value is double n && double.IsFinite(n) ? n.ToString("N3", Hu) : "nincs adat";

    public static readonly DependencyProperty ResultProperty = DependencyProperty.Register(nameof(Result), typeof(CombinedAnalysisResult), typeof(PlanGraphView), new PropertyMetadata(null, (d, _) => ((PlanGraphView)d).Refresh()));
    public CombinedAnalysisResult? Result
    {
        get => (CombinedAnalysisResult?)GetValue(ResultProperty); set => SetValue(ResultProperty, value);
    }
    public static readonly DependencyProperty SelectedNodeProperty = DependencyProperty.Register(nameof(SelectedNode), typeof(PlanNode), typeof(PlanGraphView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) =>
    {
        var view = (PlanGraphView)d;
        if (e.NewValue is PlanNode node && view._cards.ContainsKey(node) && !ReferenceEquals(view._selected, node))
            view.Select(node);
    }));
    public PlanNode? SelectedNode
    {
        get => (PlanNode?)GetValue(SelectedNodeProperty); set => SetValue(SelectedNodeProperty, value);
    }
    public static readonly DependencyProperty ShowDetailsProperty = DependencyProperty.Register(nameof(ShowDetails), typeof(bool), typeof(PlanGraphView), new PropertyMetadata(true, (d, _) => ((PlanGraphView)d).UpdateDetails()));
    public bool ShowDetails
    {
        get => (bool)GetValue(ShowDetailsProperty); set => SetValue(ShowDetailsProperty, value);
    }
    public static readonly DependencyProperty CounterpartRootProperty = DependencyProperty.Register(nameof(CounterpartRoot), typeof(PlanNode), typeof(PlanGraphView), new PropertyMetadata(null, (d, _) => { var view = (PlanGraphView)d; if (view.Result is not null) view.Select(view._selected); }));
    public PlanNode? CounterpartRoot
    {
        get => (PlanNode?)GetValue(CounterpartRootProperty); set => SetValue(CounterpartRootProperty, value);
    }
    public static readonly DependencyProperty FocusGroupProperty = DependencyProperty.Register(nameof(FocusGroup), typeof(string), typeof(PlanGraphView), new PropertyMetadata(null, (d, _) => { var view = (PlanGraphView)d; if (view.Result is not null && view._selected is not null) view.Select(view._selected); }));
    public string? FocusGroup
    {
        get => (string?)GetValue(FocusGroupProperty); set => SetValue(FocusGroupProperty, value);
    }
    // Exercise mode shows evidence without automatically explaining the answer.
    public bool IsExercise
    {
        get; set;
    }
    public PlanGraphView()
    {
        InitializeComponent();
        Unloaded += (_, _) => SaveViewState();
        Loaded += (_, _) => { if (_graph is null && Result is not null) Refresh(); UpdateDetails(); };
    }
    private void UpdateDetails()
    {
        if (DetailsBorder is null)
            return;
        DetailsBorder.Visibility = ShowDetails ? Visibility.Visible : Visibility.Collapsed;
        DetailColumn.Width = ShowDetails ? new GridLength(260) : new GridLength(0);
        DetailsSplitter.Visibility = ShowDetails ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Refresh()
    {
        if (GraphCanvas is null)
            return;
        SaveViewState();
        _comparisonNodes.Clear();
        PlanChanged?.Invoke(this, EventArgs.Empty);
        _collapsed.Clear();
        _cards.Clear();
        GraphCanvas.Children.Clear();
        Details.Children.Clear();
        SelectionCaption.Text = "";
        EmptyLabel.Visibility = Result is null ? Visibility.Visible : Visibility.Collapsed;
        if (Result is null)
        {
            _result = null!;
            _graph = null!;
            GraphCanvas.Width = GraphCanvas.Height = 0;
            PlanCaption.Text = "Nincs megjeleníthető terv.";
            return;
        }
        _result = Result;
        _viewStates.TryGetValue(_result.Pair.Plan, out var saved);
        _selected = saved?.Selected ?? _result.Pair.Plan.Root;
        if (saved is not null)
            foreach (var node in saved.Collapsed)
                _collapsed.Add(node);
        PlanCaption.Text = $"{_result.Pair.Plan.PlanIndex}. terv • Teljes végrehajtási idő: {Number(_result.ExecutionTime)} ms";
        Draw();
        if (saved is null)
            Dispatcher.BeginInvoke(new Action(Fit));
        else
        {
            SetZoom(saved.Zoom);
            Dispatcher.BeginInvoke(new Action(() => { GraphScroll.ScrollToHorizontalOffset(saved.Horizontal); GraphScroll.ScrollToVerticalOffset(saved.Vertical); }));
        }
    }

    private void Draw()
    {
        _graph = PlanGraph.Build(_result.Pair.Plan.Root, _collapsed);
        GraphCanvas.Children.Clear();
        _cards.Clear();
        GraphCanvas.Width = _graph.Width;
        GraphCanvas.Height = _graph.Height;
        foreach (var edge in _graph.Edges)
        {
            double x1 = edge.Parent.X + PlanGraph.CardWidth / 2, y1 = edge.Parent.Y + PlanGraph.CardHeight;
            double x2 = edge.Child.X + PlanGraph.CardWidth / 2, y2 = edge.Child.Y;
            GraphCanvas.Children.Add(new Polyline
            {
                Stroke = Color("#648299"),
                StrokeThickness = 2,
                Points = new PointCollection { new(x2, y2), new(x2, (y1 + y2) / 2), new(x1, (y1 + y2) / 2), new(x1, y1) }
            });
            GraphCanvas.Children.Add(new Polygon { Fill = Color("#648299"), Points = new PointCollection { new(x1, y1), new(x1 - 5, y1 + 9), new(x1 + 5, y1 + 9) } });
        }
        foreach (var item in _graph.Nodes)
        {
            var node = item.Node;
            int count = _result.PlanFindings.Count(f => ReferenceEquals(f.Node, node));
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = node.NodeType, FontSize = 16, FontWeight = FontWeights.SemiBold });
            content.Children.Add(new TextBlock { Text = node.RelationName ?? "", TextTrimming = TextTrimming.CharacterEllipsis });
            content.Children.Add(new TextBlock { Text = $"Becsült sor: {Number(node.PlanRows)}" });
            content.Children.Add(new TextBlock { Text = node.ActualLoops == 0 ? "Nem futott le (0 ismétlés)" : $"Mért sor / végrehajtás: {Number(node.ActualRows)}" });
            if (count > 0)
                content.Children.Add(new TextBlock { Text = $"● {count} tervmegfigyelés", Foreground = Color("#AC5B09"), FontWeight = FontWeights.SemiBold });
            var select = new Button { Content = content, Foreground = Color("#171D2D"), HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = IsExercise ? null : PlanOperatorGuide.Describe(node.NodeType) };
            select.Click += (_, _) => { Select(node); NodeChosen?.Invoke(this, EventArgs.Empty); };
            var panel = new DockPanel();
            if (node.Children.Count > 0)
            {
                var toggle = new Button { Foreground = Color("#171D2D"), Content = item.Collapsed ? $"＋ {node.Children.Count} ág kibontása" : "− Ágak összecsukása", Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(0), BorderThickness = new Thickness(0), Background = Color("#E5EDF5") };
                DockPanel.SetDock(toggle, Dock.Bottom);
                toggle.Click += (_, _) => { if (!_collapsed.Add(node)) _collapsed.Remove(node); _selected = node; Draw(); };
                panel.Children.Add(toggle);
            }
            panel.Children.Add(select);
            var card = new Border { Width = PlanGraph.CardWidth, Height = PlanGraph.CardHeight, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 243, 245)), Child = panel };
            Canvas.SetLeft(card, item.X);
            Canvas.SetTop(card, item.Y);
            _cards[node] = card;
            GraphCanvas.Children.Add(card);
        }
        Select(_selected);
    }

    private void Select(PlanNode node)
    {
        _selected = node;
        SetCurrentValue(SelectedNodeProperty, node);
        SelectionCaption.Text = IsExercise ? "Kattints egy műveletre a nyers adatok megtekintéséhez." : node.NodeType + " • " + PlanNodeNarrative.Describe(node);
        var changed = CounterpartRoot is null ? new HashSet<string>() : PlanStructureComparison.ChangedKeys(_result.Pair.Plan.Root, CounterpartRoot);
        foreach (var pair in _cards)
            pair.Value.BorderThickness = new Thickness(2);
        foreach (var pair in _cards)
            pair.Value.BorderBrush = Color(ReferenceEquals(pair.Key, node) ? "#008B91" : changed.Contains(PlanStructureComparison.Key(pair.Key)) ? "#8854C0" : "#CBD6E1");
        Details.Children.Clear();
        void Text(string text, bool heading = false) => Details.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Color("#171D2D"), FontSize = heading ? 17 : 13, FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, heading ? 16 : 5, 0, 5) });
        foreach (var card in _cards.Where(c => PlanStructureComparison.Key(c.Key) == FocusGroup))
        {
            card.Value.BorderBrush = Brushes.DarkGoldenrod;
            card.Value.BorderThickness = new Thickness(4);
        }
        foreach (var card in _cards.Where(c => _comparisonNodes.Contains(c.Key)))
        {
            card.Value.BorderBrush = Brushes.DarkGoldenrod;
            card.Value.BorderThickness = new Thickness(4);
        }
        if (IsExercise)
            return;
        Text(node.NodeType + (node.RelationName is null ? "" : " • " + node.RelationName), true);
        Text("Mit csinál?", true);
        Text(PlanOperatorGuide.Describe(node.NodeType));
        Text("Mit mutatnak a számok?", true);
        Text($"Becsült kimeneti sor: {Number(node.PlanRows)}\nMért kimeneti sor / végrehajtás: {Number(node.ActualRows)}\nVégrehajtások száma: {Number(node.ActualLoops)}\nÁtlagos idő / végrehajtás: {Number(node.ActualTotalTime)} ms\nBecsült teljes költség: {Number(node.TotalCost)}");
        Text("Az idő a gyermekműveleteket is tartalmazza: a kártyák időit nem szabad összeadni. A költség nem ezredmásodperc. Hiányzó mérési adat nem jelent nullát.");
        if (node.PlanRows is not null || node.ActualRows is not null)
            Details.Children.Add(new KnowledgeLinkButton { RuleId = "ROW_ESTIMATE_MISMATCH", Content = "Hogyan olvassam a sorszámokat?" });
        Text("Kapcsolódó megállapítások", true);
        var findings = _result.PlanFindings.Where(f => ReferenceEquals(f.Node, node)).ToArray();
        if (findings.Length == 0)
            Text("A jelenlegi szabályok ehhez a művelethez nem adtak találatot. Ez önmagában nem bizonyít optimális tervet.");
        foreach (var finding in findings)
        {
            Text(finding.Title, true);
            Text(finding.Brief);
            Text(finding.NextStep);
            Details.Children.Add(new KnowledgeLinkButton { RuleId = finding.RuleId });
        }

        var linked = _result.CombinedFindings.Where(f => ReferenceEquals(f.RelatedPlanFinding.Node, node)).ToArray();
        if (linked.Length > 0)
            Text("Kapcsolat az SQL-lel", true);
        foreach (var finding in linked)
        {
            Text(finding.Title, true);
            Text(finding.SqlObservation);
            Text(finding.PlanObservation);
        }
        var raw = new StackPanel();
        foreach (var property in node.AdditionalProperties.OrderBy(p => p.Key))
            raw.Children.Add(new TextBlock { Text = property.Key + ": " + property.Value, Foreground = Color("#171D2D"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) });
        Details.Children.Add(new Expander { Header = "Részletes EXPLAIN-adatok", Foreground = Color("#171D2D"), Content = raw, Margin = new Thickness(0, 16, 0, 0) });
    }
    private void SetZoom(double value)
    {
        GraphScale.ScaleX = GraphScale.ScaleY = Math.Clamp(value, .1, 2);
        ZoomLabel.Text = $"{GraphScale.ScaleX:P0}";
    }
    private void Fit()
    {
        if (_graph is not null && GraphScroll.ViewportWidth > 0 && GraphScroll.ViewportHeight > 0)
            SetZoom(Math.Min(GraphScroll.ViewportWidth / _graph.Width, GraphScroll.ViewportHeight / _graph.Height));
    }
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(GraphScale.ScaleX / 1.2);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(GraphScale.ScaleX * 1.2);
    private void Fit_Click(object sender, RoutedEventArgs e) => Fit();
    private void ExpandAll_Click(object sender, RoutedEventArgs e)
    {
        if (Result is null)
            return;
        _collapsed.Clear();
        Draw();
        Fit();
    }
}
