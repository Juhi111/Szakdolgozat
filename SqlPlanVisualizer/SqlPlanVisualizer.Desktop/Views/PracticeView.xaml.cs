using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Practice;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views;

/// <summary>A gyakorló nézetmodellhez kapcsolja a tervkattintást, a látható EXPLAIN-adatokat és a megerősítő párbeszédeket.</summary>
public partial class PracticeView : UserControl
{
    public PracticeViewModel ViewModel { get; } = new();
    public PracticeSession Session => ViewModel.Session;
    public bool HasProgress => ViewModel.HasProgress;
    public event EventHandler<KnowledgeArticleEventArgs>? ArticleRequested;
    /// <summary>Beköti a feladatváltást és a tervkattintást, miközben a gyakorlóállapotot saját nézetmodellben tartja.</summary>
    public PracticeView()
    {
        InitializeComponent();
        DataContext = ViewModel;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ViewModel.Current)) return;
            QuestionScroll.ScrollToTop();
            PlanTabs.SelectedIndex = 0;
            Graph.SetCurrentValue(PlanGraphView.ResultProperty, ViewModel.Plan);
            if (ViewModel.DraftNode is { } node) Graph.SelectedNode = node;
            UpdateRaw(ViewModel.DraftNode, false);
        };
        Graph.NodeChosen += (_, _) => ChooseNode(Graph.SelectedNode, false);
        OtherGraph.NodeChosen += (_, _) => ChooseNode(OtherGraph.SelectedNode, true);
        UpdateRaw(null, false);
    }
    public bool ConfirmClose() => !HasProgress || Confirm("A folyamatban lévő gyakorlás eredménye nem kerül mentésre. Bezárod?", "Gyakorlótér");
    /// <summary>A nézet szülőablakához rendelt megerősítést mutatja, ha a folyamatban lévő eredmény elveszne.</summary>
    private bool Confirm(string message, string title)
    {
        var owner = Window.GetWindow(this);
        var result = owner is null ? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }
    /// <summary>Megerősítés után új gyakorló- vagy vizsgamódú feladatsort indít.</summary>
    private void Start(PracticeMode mode)
    {
        if (HasProgress && !Confirm("Az új feladatsor törli a jelenlegi gyakorlás válaszait. Folytatod?", "Új feladatsor")) return;
        ViewModel.Reset(mode);
        MainTabs.SelectedIndex = 0;
    }
    private void Guided_Click(object sender, RoutedEventArgs e) => Start(PracticeMode.Guided);
    private void Test_Click(object sender, RoutedEventArgs e) => Start(PracticeMode.Test);
    /// <summary>A tervkattintásból válaszpiszkozatot készít és megmutatja a csomópont nyers mezőit.</summary>
    private void ChooseNode(PlanNode? node, bool other)
    {
        if (node is null) return;
        UpdateRaw(node, other);
        RawData.BringIntoView();
        if (!other) ViewModel.ChooseNode(node);
    }
    /// <summary>A kijelölt csomópont olvasható EXPLAIN-mezőit tölti a feladat melletti adatsávba.</summary>
    private void UpdateRaw(PlanNode? node, bool other)
    {
        if (node is null)
        {
            RawData.Text = "Kattints egy műveletre a tervben.";
            return;
        }
        string F(double? x) => x?.ToString("0.###", CultureInfo.InvariantCulture) ?? "nincs adat";
        RawData.Text = (other ? "Másik terv" : "Mintaterv") + " • " + node.NodeType + (node.RelationName is null ? "" : " • " + node.RelationName) +
            $"\nBecsült sorok (Plan Rows): {F(node.PlanRows)}\nTényleges sorok / végrehajtás (Actual Rows): {F(node.ActualRows)} | Ismétlések (Loops): {F(node.ActualLoops)}\nIdő / végrehajtás, a gyermekekkel együtt: {F(node.ActualTotalTime)} ms | Becsült költség: {F(node.TotalCost)}\n" +
            string.Join("\n", node.AdditionalProperties.Select(p => p.Key + ": " + p.Value));
    }
    /// <summary>Ellenőrzi a válaszpiszkozatot és az értékelési részhez görget.</summary>
    private void Submit_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Submit();
        FeedbackBorder.UpdateLayout();
        FeedbackBorder.BringIntoView();
    }
    private void Hint_Click(object sender, RoutedEventArgs e) => ViewModel.Hint();
    private void Previous_Click(object sender, RoutedEventArgs e) => ViewModel.Move(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => ViewModel.Move(1);
    private void Unanswered_Click(object sender, RoutedEventArgs e) => ViewModel.MoveToUnanswered();
    private void Article_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CanShowArticle) RequestArticle(ViewModel.Current!.ArticleId);
    }
    private void ResultArticle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PracticeResultItem result }) RequestArticle(result.ArticleId);
    }
    /// <summary>A feladat magyarázatának megnyitását a befogadó főablaktól kéri.</summary>
    private void RequestArticle(string id)
    {
        var args = new KnowledgeArticleEventArgs(KnowledgeTextBlock.ArticleRequestedEvent, id);
        ArticleRequested?.Invoke(this, args);
        if (!args.Handled) KnowledgeWindowService.Open(Window.GetWindow(this), id);
    }
    /// <summary>Lezárja a feladatsort, majd sikeres lezárás esetén az értékelési fülre lép.</summary>
    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Finish();
        if (Session.IsFinished) MainTabs.SelectedItem = ResultsTab;
    }
}
