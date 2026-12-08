using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Practice;
using SqlPlanVisualizer.Core.Visualization;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.Controls;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class PracticeView : UserControl
{
    public PracticeSession Session { get; private set; } = new(PracticeMode.Guided);
    private readonly Dictionary<string, string> _drafts = new();
    private PracticeExercise? Current => ExercisePicker.SelectedItem as PracticeExercise;
    private bool _rendering;
    public PracticeView()
    {
        InitializeComponent();
        Graph.NodeChosen += (_, _) => ChooseNode(Graph.SelectedNode, false);
        OtherGraph.NodeChosen += (_, _) => ChooseNode(OtherGraph.SelectedNode, true);
        Reset(PracticeMode.Guided);
    }
    public bool HasProgress => !Session.IsFinished && (Session.Answered > 0 || _drafts.Count > 0);
    public event EventHandler<KnowledgeArticleEventArgs>? ArticleRequested;
    public bool ConfirmClose() => !HasProgress || Confirm("A folyamatban lévő gyakorlás eredménye nem kerül mentésre. Bezárod?", "Gyakorlótér");
    private bool Confirm(string message, string title)
    {
        var owner = Window.GetWindow(this);
        var result = owner is null ? MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }
    private void RequestArticle(string id)
    {
        var args = new KnowledgeArticleEventArgs(KnowledgeTextBlock.ArticleRequestedEvent, id);
        ArticleRequested?.Invoke(this, args);
        if (!args.Handled) KnowledgeWindowService.Open(Window.GetWindow(this), id);
    }
    private void Reset(PracticeMode mode)
    {
        Session = new(mode);
        _drafts.Clear();
        ResultsTab.IsEnabled = false;
        ResultsPanel.Children.Clear();
        MainTabs.SelectedIndex = 0;
        ExercisePicker.ItemsSource = Session.Exercises;
        ExercisePicker.SelectedIndex = 0;
        RenderQuestion();
    }
    private void Start(PracticeMode mode)
    {
        if (HasProgress && !Confirm("Az új feladatsor törli a jelenlegi gyakorlás válaszait. Folytatod?", "Új feladatsor"))
            return;
        Reset(mode);
    }
    private void Guided_Click(object sender, RoutedEventArgs e) => Start(PracticeMode.Guided);
    private void Test_Click(object sender, RoutedEventArgs e) => Start(PracticeMode.Test);
    private void Exercise_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsInitialized && Current is not null)
            RenderQuestion();
    }
    private static CombinedAnalysisResult Result(PracticeNode plan) => new(new(new() { StatementIndex = 1, StatementType = "SELECT" }, new(1, plan.ToPlanNode())), [], []) { IsOffline = true };
    private bool Locked => Session.IsFinished || Session.Mode == PracticeMode.Test && Current is { } e && Session.First(e.Id) is not null;
    private void RenderQuestion()
    {
        if (Current is not { } e)
            return;
        _rendering = true;
        QuestionMeta.Text = $"{ExercisePicker.SelectedIndex + 1} / {Session.Exercises.Count} • {e.Topic} • {e.Level}";
        QuestionTitle.Text = e.Title;
        ContextText.Text = e.Context;
        QuestionText.Text = e.Question;
        SqlBox.Text = e.Sql;
        Graph.Result = Result(e.Plan);
        OtherGraph.Result = e.ComparisonPlan is null ? null : Result(e.ComparisonPlan);
        ComparisonTab.Visibility = e.ComparisonPlan is null ? Visibility.Collapsed : Visibility.Visible;
        PlanTabs.SelectedIndex = 0;
        AnswersPanel.Children.Clear();
        foreach (var option in e.Options)
        {
            var radio = new RadioButton
            {
                Content = new TextBlock { Text = option.Text, TextWrapping = TextWrapping.Wrap },
                GroupName = "PracticeAnswer",
                Tag = option.Id,
                Padding = new Thickness(10),
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(228, 235, 240)),
                Margin = new Thickness(0, 4, 0, 4),
                IsChecked = _drafts.GetValueOrDefault(e.Id) == option.Id,
                IsEnabled = !Locked
            };
            radio.Checked += (_, _) => { if (!_rendering) { _drafts[e.Id] = option.Id; RenderState(); } };
            AnswersPanel.Children.Add(radio);
        }
        UpdateRaw(Graph.SelectedNode, false);
        _rendering = false;
        RenderState();
    }
    private void ChooseNode(PlanNode? node, bool other)
    {
        if (Current is not { } e || node is null)
            return;
        UpdateRaw(node, other);
        if (e.Kind == "node" && !other && !Locked)
        {
            var item = PlanGraph.Build(Graph.Result!.Pair.Plan.Root).Nodes.First(n => ReferenceEquals(n.Node, node));
            _drafts[e.Id] = item.Path;
            RenderState();
        }
    }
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
    private void RenderState()
    {
        if (Current is not { } e)
            return;
        var latest = Session.Latest(e.Id);
        bool guided = Session.Mode == PracticeMode.Guided;
        ProgressText.Text = $"{(guided ? "Gyakorlás" : "Tudáspróba")} • {Session.Answered} / {Session.Exercises.Count} válasz rögzítve" +
            (Session.IsFinished ? $" • Lezárva: {Session.Score} elsőre helyes válasz" : guided ? " • A pontszám az első választ méri; az újrapróbálkozás tanulásra szolgál." : " • Visszajelzés a végén; a rögzített válasz nem módosítható.");
        ProgressBar.Maximum = Session.Exercises.Count;
        ProgressBar.Value = Session.Answered;
        QuestionNavigation.Children.Clear();
        for (int i = 0; i < Session.Exercises.Count; i++)
        {
            int index = i;
            var question = Session.Exercises[i];
            bool answered = Session.First(question.Id) is not null;
            var button = new Button
            {
                Content = $"{i + 1}" + (answered ? " ✓" : ""),
                ToolTip = question.Title + (answered ? " — válasz rögzítve" : " — még nincs válasz"),
                Padding = new Thickness(10, 5, 10, 5),
                MinWidth = 38,
                FontWeight = i == ExercisePicker.SelectedIndex ? FontWeights.Bold : FontWeights.Normal,
                Background = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(i == ExercisePicker.SelectedIndex ? "#C3DFED" : answered ? "#E4F1EB" : "#E4EBF0")!
            };
            button.Click += (_, _) => ExercisePicker.SelectedIndex = index;
            QuestionNavigation.Children.Add(button);
        }
        UnansweredButton.IsEnabled = Session.Answered < Session.Exercises.Count;
        var draft = _drafts.GetValueOrDefault(e.Id);
        NodeAnswerText.Visibility = e.Kind == "node" ? Visibility.Visible : Visibility.Collapsed;
        NodeAnswerText.Text = e.Kind != "node" ? "" : draft is null ? "Válaszhoz kattints egy csomópontra a Mintatervben, majd ellenőrizd!" :
            "Kijelölt válasz: " + PlanGraph.Build(Graph.Result!.Pair.Plan.Root).Nodes.First(n => n.Path == draft).Node.NodeType;
        SubmitButton.Content = guided ? "Válasz ellenőrzése" : "Válasz rögzítése";
        SubmitButton.IsEnabled = !Locked && draft is not null;
        HintButton.Visibility = guided && !Session.IsFinished ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = Session.HasHint(e.Id) ? "Segítség: " + e.Hint : "";
        FeedbackBorder.Visibility = latest is null ? Visibility.Collapsed : Visibility.Visible;
        FeedbackText.Text = latest is null ? "" : "Legutóbb rögzített válasz:\n" + Session.Feedback(e.Id);
        SolutionButton.Visibility = e.Kind == "node" && latest is not null && (guided || Session.IsFinished) ? Visibility.Visible : Visibility.Collapsed;
        ArticleButton.Visibility = latest is not null && (guided || Session.IsFinished) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var radio in AnswersPanel.Children.OfType<RadioButton>())
            radio.IsEnabled = !Locked;
        PreviousButton.IsEnabled = ExercisePicker.SelectedIndex > 0;
        NextButton.IsEnabled = ExercisePicker.SelectedIndex < Session.Exercises.Count - 1;
        FinishButton.IsEnabled = Session.CanFinish && !Session.IsFinished;
        FinishButton.ToolTip = Session.CanFinish ? "Összesítés és témánkénti visszajelzés" : "A lezáráshoz minden feladatra adj választ.";
    }
    private void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } question || !_drafts.TryGetValue(question.Id, out var answer) || Locked)
            return;
        Session.Submit(question.Id, answer);
        RenderState();
    }
    private void Hint_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { } q)
        {
            Session.RequestHint(q.Id);
            RenderState();
        }
    }
    private void Article_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { } q && (Session.Mode == PracticeMode.Guided || Session.IsFinished))
            RequestArticle(q.ArticleId);
    }
    private void Solution_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { Kind: "node" } q || Session.Latest(q.Id) is null || Session.Mode == PracticeMode.Test && !Session.IsFinished)
            return;
        var target = PlanGraph.Build(Graph.Result!.Pair.Plan.Root).Nodes.Single(n => n.Path == q.Answer).Node;
        PlanTabs.SelectedIndex = 0;
        Graph.FocusComparisonNodes([target]);
        UpdateRaw(target, false);
    }
    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (ExercisePicker.SelectedIndex > 0)
            ExercisePicker.SelectedIndex--;
    }
    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (ExercisePicker.SelectedIndex < Session.Exercises.Count - 1)
            ExercisePicker.SelectedIndex++;
    }
    private void Unanswered_Click(object sender, RoutedEventArgs e)
    {
        for (int offset = 1; offset <= Session.Exercises.Count; offset++)
        {
            int index = (ExercisePicker.SelectedIndex + offset) % Session.Exercises.Count;
            if (Session.First(Session.Exercises[index].Id) is null)
            {
                ExercisePicker.SelectedIndex = index;
                return;
            }
        }
    }
    private static TextBlock Text(string text, double size = 14) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) };
    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        if (!Session.CanFinish)
            return;
        Session.Finish();
        RenderState();
        RenderResults();
        ResultsTab.IsEnabled = true;
        MainTabs.SelectedItem = ResultsTab;
    }
    private void RenderResults()
    {
        ResultsPanel.Children.Clear();
        ResultsPanel.Children.Add(Text($"Eredmény: {Session.Score} / {Session.Exercises.Count} elsőre helyes válasz", 24));
        if (Session.Mode == PracticeMode.Guided)
            ResultsPanel.Children.Add(Text($"Ebből segítség nélkül: {Session.UnassistedScore}. Az újrapróbálkozások nem írják felül az első válasz pontszámát."));
        ResultsPanel.Children.Add(Text("Ez a feladatsor visszajelzést ad a megértésről, nem minősítés vagy teljes körű tudásmérés. Az alkalmazás bezárásával az eredmény elvész."));
        foreach (var topic in Session.Topics)
            ResultsPanel.Children.Add(Text($"{topic.Topic}: {topic.Correct} / {topic.Total} elsőre helyes", 17));
        foreach (var q in Session.Exercises)
        {
            var first = Session.First(q.Id)!;
            var panel = new StackPanel();
            panel.Children.Add(Text(q.Title + (first.Correct ? " — elsőre helyes" : " — érdemes átismételni"), 18));
            panel.Children.Add(Text("Első válasz: " + AnswerLabel(q, first.Answer) + (first.UsedHint ? " (segítséggel)" : "")));
            panel.Children.Add(Text("Helyes válasz: " + AnswerLabel(q, q.Answer)));
            panel.Children.Add(Text(q.Explanation));
            if (!first.Correct && q.Kind == "choice")
                panel.Children.Add(Text("Miért nem jó az első választás? " + q.Options.Single(o => o.Id == first.Answer).Feedback));
            var link = new Button { Content = "Kapcsolódó tudástári magyarázat ↗", HorizontalAlignment = HorizontalAlignment.Left };
            link.Click += (_, _) => RequestArticle(q.ArticleId);
            panel.Children.Add(link);
            ResultsPanel.Children.Add(new Border { Child = panel, Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(228, 235, 240)), CornerRadius = new CornerRadius(6), Padding = new Thickness(16), Margin = new Thickness(0, 10, 0, 0) });
        }
    }
    private static string AnswerLabel(PracticeExercise q, string answer)
    {
        if (q.Kind == "choice")
            return q.Options.Single(o => o.Id == answer).Text;
        var n = PlanGraph.Build(q.Plan.ToPlanNode()).Nodes.Single(n => n.Path == answer).Node;
        return n.NodeType + (n.RelationName is null ? "" : " • " + n.RelationName);
    }
}
