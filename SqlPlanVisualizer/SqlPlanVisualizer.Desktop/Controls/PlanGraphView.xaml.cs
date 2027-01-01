using System.Runtime.CompilerServices;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;

namespace SqlPlanVisualizer.Desktop.Controls;

/// <summary>Csak megjelenítésre szolgáló gráf: a csomópontok megnyitása és kijelölése nem futtat SQL-t.</summary>
public partial class PlanGraphView : UserControl
{
    public event EventHandler? NodeChosen;
    public event EventHandler? PlanChanged;
    private readonly HashSet<PlanNode> _comparisonNodes = new();
    /// <summary>Kibontja a kiemelendő csomópontok őseit, majd a rajzolás után látható helyre görgeti a kijelölést.</summary>
    public void FocusComparisonNodes(IEnumerable<PlanNode> nodes)
    {
        var targets = nodes.ToHashSet();
        if (_comparisonNodes.Count == 0 && targets.Count == 0) return;
        _comparisonNodes.Clear();
        _comparisonNodes.UnionWith(targets);
        if (Result is null)
            return;
        bool layoutChanged = false;
        // Csak a célhoz vezető ősi ágakat nyitjuk ki, a többi összecsukott ág állapota megmarad.
        bool Reveal(PlanNode node)
        {
            bool hasTarget = _comparisonNodes.Contains(node);
            foreach (var child in node.Children)
                if (Reveal(child))
                {
                    layoutChanged |= _collapsed.Remove(node);
                    hasTarget = true;
                }
            return hasTarget;
        }
        Reveal(Result.Pair.Plan.Root);
        if (_comparisonNodes.FirstOrDefault() is { } first)
            _selected = first;
        if (layoutChanged) Draw();
        else Select(_selected);
        if (_graph.Nodes.FirstOrDefault(n => ReferenceEquals(n.Node, _selected)) is { } item && _comparisonNodes.Count > 0)
            Dispatcher.BeginInvoke(new Action(() => { GraphScroll.ScrollToHorizontalOffset(Math.Max(0, item.X * GraphScale.ScaleX - GraphScroll.ViewportWidth / 3)); GraphScroll.ScrollToVerticalOffset(Math.Max(0, item.Y * GraphScale.ScaleY - 40)); }));
    }
    private sealed record ViewState(PlanNode Selected, PlanNode[] Collapsed, double Zoom, double Horizontal, double Vertical);
    // A nézet állapota csak addig él, amíg a tervet a munkamenet vagy az előzmény ténylegesen használja.
    private readonly ConditionalWeakTable<ExecutionPlan, ViewState> _viewStates = new();
    /// <summary>Tervenként eltárolja a kijelölést, az összecsukott ágakat, a nagyítást és a görgetést.</summary>
    private void SaveViewState()
    {
        if (_result is not null && _graph is not null)
        {
            _viewStates.Remove(_result.Pair.Plan);
            _viewStates.Add(_result.Pair.Plan, new(_selected, _collapsed.ToArray(), GraphScale.ScaleX, GraphScroll.HorizontalOffset, GraphScroll.VerticalOffset));
        }
    }
    private CombinedAnalysisResult _result = null!;
    private readonly HashSet<PlanNode> _collapsed = new();
    private readonly Dictionary<PlanNode, Border> _cards = new();
    private PlanGraph _graph = null!;
    private PlanNode _selected = null!;
    private HashSet<string> _changedKeys = new();
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static readonly IReadOnlyDictionary<string, Brush> Palette = new[]
    {
        "#648299", "#AC5B09", "#171D2D", "#E5EDF5", "#008B91", "#8854C0", "#CBD6E1", "#F0F3F5"
    }.ToDictionary(hex => hex, hex =>
    {
        var brush = (Brush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    });
    private static Brush Color(string hex) => Palette[hex];
    private static string Number(double? value) => value is double n && double.IsFinite(n) ? n.ToString("N3", Hu) : "nincs adat";
    private static string Rows(double? value) => value is double n && double.IsFinite(n) ? n.ToString("#,0.###", Hu) : "nincs adat";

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
    public static readonly DependencyProperty CounterpartRootProperty = DependencyProperty.Register(nameof(CounterpartRoot), typeof(PlanNode), typeof(PlanGraphView), new PropertyMetadata(null, (d, _) => { var view = (PlanGraphView)d; view.UpdateChangedKeys(); if (view.Result is not null) view.Select(view._selected); }));
    public PlanNode? CounterpartRoot
    {
        get => (PlanNode?)GetValue(CounterpartRootProperty); set => SetValue(CounterpartRootProperty, value);
    }
    public static readonly DependencyProperty FocusGroupProperty = DependencyProperty.Register(nameof(FocusGroup), typeof(string), typeof(PlanGraphView), new PropertyMetadata(null, (d, _) => { var view = (PlanGraphView)d; if (view.Result is not null && view._selected is not null) view.Select(view._selected); }));
    public string? FocusGroup
    {
        get => (string?)GetValue(FocusGroupProperty); set => SetValue(FocusGroupProperty, value);
    }
    // Gyakorló módban a tervadatokat mutatjuk meg, a válasz magyarázatát nem.
    public bool IsExercise { get; set; }
    /// <summary>A WPF életciklusához köti a nézetállapot mentését és az első rajzolást.</summary>
    public PlanGraphView()
    {
        InitializeComponent();
        Unloaded += (_, _) => SaveViewState();
        Loaded += (_, _) => { if (_graph is null && Result is not null) Refresh(); UpdateDetails(); };
    }
    /// <summary>A részletpanel láthatóságához igazítja az oszlopszélességet és a kijelölt csomópont magyarázatát.</summary>
    private void UpdateDetails()
    {
        if (DetailsBorder is null)
            return;
        DetailsBorder.Visibility = ShowDetails ? Visibility.Visible : Visibility.Collapsed;
        DetailColumn.Width = ShowDetails ? new GridLength(260) : new GridLength(0);
        DetailsSplitter.Visibility = ShowDetails ? Visibility.Visible : Visibility.Collapsed;
        FillDetails();
    }
    /// <summary>Új eredményhez újrarajzolja a gráfot; ismert tervnél visszaállítja a korábbi nézetállapotot.</summary>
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
        EmptyLabel.Visibility = Result is null ? Visibility.Visible : Visibility.Collapsed;
        if (Result is null)
        {
            _result = null!;
            _graph = null!;
            _selected = null!;
            SetCurrentValue(SelectedNodeProperty, null);
            GraphCanvas.Width = GraphCanvas.Height = 0;
            PlanCaption.Text = "Nincs megjeleníthető terv.";
            return;
        }
        _result = Result;
        UpdateChangedKeys();
        _viewStates.TryGetValue(_result.Pair.Plan, out var saved);
        _selected = saved?.Selected ?? _result.Pair.Plan.Root;
        if (saved is not null)
            foreach (var node in saved.Collapsed)
                _collapsed.Add(node);
        PlanCaption.Text = _result.ExecutionTime is double time ? $"Teljes futásidő: {Number(time)} ms" : "Teljes futásidő: még nincs mérési adat";
        Draw();
        if (saved is null)
            Dispatcher.BeginInvoke(new Action(Fit));
        else
        {
            SetZoom(saved.Zoom);
            Dispatcher.BeginInvoke(new Action(() => { GraphScroll.ScrollToHorizontalOffset(saved.Horizontal); GraphScroll.ScrollToVerticalOffset(saved.Vertical); }));
        }
    }

    /// <summary>A Core által kiszámított elrendezésből WPF-éleket és kattintható csomópontkártyákat készít.</summary>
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
        var findingsByNode = _result.PlanFindings.ToLookup(finding => finding.Node, ReferenceEqualityComparer.Instance);
        foreach (var item in _graph.Nodes)
        {
            var node = item.Node;
            int count = findingsByNode[node].Count();
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = node.NodeType, FontSize = 16, FontWeight = FontWeights.SemiBold });
            content.Children.Add(new TextBlock { Text = node.RelationName ?? "", TextTrimming = TextTrimming.CharacterEllipsis });
            content.Children.Add(new TextBlock { Text = $"Becsült sor: {Rows(node.PlanRows)}" });
            content.Children.Add(new TextBlock { Text = node.ActualLoops == 0 ? "Nem futott le" : $"Mért sor: {Rows(node.ActualRows)}", ToolTip = "Egy végrehajtásra jutó átlagos sorszám" });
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
            var card = new Border { Width = PlanGraph.CardWidth, Height = PlanGraph.CardHeight, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), Background = Color("#F0F3F5"), Child = panel };
            Canvas.SetLeft(card, item.X);
            Canvas.SetTop(card, item.Y);
            _cards[node] = card;
            GraphCanvas.Children.Add(card);
        }
        Select(_selected);
    }

    /// <summary>A kötés megtartásával frissíti a kijelölést, a kiemeléseket és a részletpanelt.</summary>
    private void Select(PlanNode node)
    {
        _selected = node;
        SetCurrentValue(SelectedNodeProperty, node);

        foreach (var (candidate, card) in _cards)
        {
            string key = PlanStructureComparison.Key(candidate);
            bool highlighted = key == FocusGroup || _comparisonNodes.Contains(candidate);
            card.BorderThickness = new Thickness(highlighted ? 4 : 2);
            card.BorderBrush = highlighted ? Brushes.DarkGoldenrod
                : Color(ReferenceEquals(candidate, node) ? "#008B91" : _changedKeys.Contains(key) ? "#8854C0" : "#CBD6E1");
        }
        FillDetails();
    }
    private void UpdateChangedKeys() => _changedKeys = Result is null || CounterpartRoot is null
        ? new() : PlanStructureComparison.ChangedKeys(Result.Pair.Plan.Root, CounterpartRoot);

    /// <summary>A kijelölt művelet saját megfigyeléseit mutatja; gyakorláskor nem fedi fel a megoldás magyarázatát.</summary>
    private void FillDetails()
    {
        Details.Children.Clear();
        if (!ShowDetails || IsExercise || _result is null || _selected is null) return;
        var node = _selected;
        PlanNodeDetailsBuilder.Fill(Details, _result, node);
        Details.Children.Insert(0, new TextBlock { Text = node.NodeType + (node.RelationName is null ? "" : " • " + node.RelationName), Foreground = Color("#171D2D"), FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
    }
    /// <summary>A megengedett tartományra szorítja a nagyítást és frissíti a százalékos feliratot.</summary>
    private void SetZoom(double value)
    {
        GraphScale.ScaleX = GraphScale.ScaleY = Math.Clamp(value, .1, 2);
        ZoomLabel.Text = $"{GraphScale.ScaleX:P0}";
    }
    /// <summary>Az elérhető nézetmérethez igazítja a teljes, jelenleg kibontott gráfot.</summary>
    private void Fit()
    {
        if (_graph is not null && GraphScroll.ViewportWidth > 0 && GraphScroll.ViewportHeight > 0)
            SetZoom(Math.Min(GraphScroll.ViewportWidth / _graph.Width, GraphScroll.ViewportHeight / _graph.Height));
    }
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(GraphScale.ScaleX / 1.2);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(GraphScale.ScaleX * 1.2);
    private void Fit_Click(object sender, RoutedEventArgs e) => Fit();
    /// <summary>Újranyitja az összes ágat és az így kapott teljes tervhez igazítja a nagyítást.</summary>
    private void ExpandAll_Click(object sender, RoutedEventArgs e)
    {
        if (Result is null)
            return;
        _collapsed.Clear();
        Draw();
        Fit();
    }
}
