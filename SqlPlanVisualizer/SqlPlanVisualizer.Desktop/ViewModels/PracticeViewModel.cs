using CommunityToolkit.Mvvm.ComponentModel;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Practice;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>A gyakorlófelület állapota; a pontozás és a válaszadás szabályai a PracticeSessionben maradnak.</summary>
public sealed partial class PracticeViewModel : ObservableObject
{
    private readonly Dictionary<string, string> _drafts = new();
    private Dictionary<string, PlanNode> _nodes = new();
    [ObservableProperty] private PracticeExercise? _current;
    public PracticeSession Session { get; private set; } = null!;
    public CombinedAnalysisResult? Plan { get; private set; }
    public CombinedAnalysisResult? ComparisonPlan { get; private set; }
    public IReadOnlyList<PracticeAnswerViewModel> Answers { get; private set; } = [];
    public IReadOnlyList<PracticeResultItem> Results { get; private set; } = [];
    public PracticeViewModel() => Reset(PracticeMode.Guided);
    public bool HasProgress => !Session.IsFinished && (Session.Answered > 0 || _drafts.Count > 0);
    public bool Guided => Session.Mode == PracticeMode.Guided;
    public bool Locked => Session.IsFinished || !Guided && Current is { } e && Session.First(e.Id) is not null;
    public bool CanAnswer => !Locked;
    private int Index => Current is null ? -1 : Session.Exercises.ToList().IndexOf(Current);
    private string? Draft => Current is null ? null : _drafts.GetValueOrDefault(Current.Id);
    public string? SelectedAnswer
    {
        get => Current?.Kind == "choice" ? Draft : null;
        set
        {
            if (Locked || value is null || value == Draft || Current is not { Kind: "choice" } e || !e.Options.Any(o => o.Id == value)) return;
            _drafts[e.Id] = value;
            foreach (var answer in Answers) answer.IsSelected = answer.Id == value;
            Refresh();
        }
    }
    public string QuestionMeta => Current is null ? "" : $"{Index + 1} / {Session.Exercises.Count} • {Current.Topic} • {Current.Level}";
    public string ProgressText => $"{(Guided ? "Gyakorlás" : "Tudáspróba")} • {Session.Answered} / {Session.Exercises.Count} válasz" + (Session.IsFinished ? $" • {Session.Score} helyes" : "");
    public string ProgressHint => Guided ? "A pontszám az első választ méri; az újrapróbálkozás tanulásra szolgál." : "Visszajelzés a feladatsor végén; a rögzített válasz nem módosítható.";
    public bool HasUnanswered => Session.Answered < Session.Exercises.Count;
    public bool IsNodeQuestion => Current?.Kind == "node";
    public PlanNode? DraftNode => Draft is { } path ? _nodes.GetValueOrDefault(path) : null;
    public string NodeAnswerText => Draft is { } path && _nodes.TryGetValue(path, out var node)
        ? "Kijelölt válasz: " + node.NodeType : "Válaszhoz kattints egy csomópontra a Mintatervben, majd ellenőrizd!";
    public string SubmitText => Guided ? "Válasz ellenőrzése" : "Válasz rögzítése";
    public bool CanSubmit => Current is not null && !Locked && Draft is not null;
    public bool CanHint => Guided && !Session.IsFinished && !HasFeedback;
    public string HintText => CanHint && Current is { } e && Session.HasHint(e.Id) ? "Segítség: " + e.Hint : "";
    public bool HasFeedback => Current is { } e && Session.Latest(e.Id) is { } attempt && attempt.Answer == Draft;
    public bool? FeedbackCorrect => CanShowArticle ? Session.Latest(Current!.Id)!.Correct : null;
    public string FeedbackTitle => !HasFeedback ? "" : FeedbackCorrect switch { true => "Helyes", false => "Helytelen", _ => "Válasz rögzítve" };
    public string FeedbackText => HasFeedback ? Session.Explanation(Current!.Id) : "";
    public bool CanShowArticle => HasFeedback && (Guided || Session.IsFinished);
    public bool CanPrevious => Index > 0;
    public bool CanNext => Index >= 0 && Index < Session.Exercises.Count - 1;
    public bool CanFinish => Session.CanFinish && !Session.IsFinished;
    public string FinishHint => Session.CanFinish ? "Összesítés és témánkénti visszajelzés" : "A lezáráshoz minden feladatra adj választ.";
    public string ResultTitle => $"Eredmény: {Session.Score} / {Session.Exercises.Count} elsőre helyes válasz";
    public string UnassistedResult => $"Ebből segítség nélkül: {Session.UnassistedScore}. Az újrapróbálkozások nem írják felül az első válasz pontszámát.";

    /// <summary>Új gyakorló vagy vizsgamódú munkamenetet készít; a korábbi piszkozatokat és értékelést törli.</summary>
    public void Reset(PracticeMode mode)
    {
        Current = null;
        Session = new(mode);
        _drafts.Clear();
        Results = [];
        OnPropertyChanged(nameof(Session));
        Current = Session.Exercises[0];
    }
    /// <summary>A feladathoz tartozó mintaterveket és válaszlehetőségeket készíti elő, megőrizve a feladat saját piszkozatát.</summary>
    partial void OnCurrentChanged(PracticeExercise? value)
    {
        Plan = value is null ? null : Result(value.Plan);
        ComparisonPlan = value?.ComparisonPlan is { } other ? Result(other) : null;
        _nodes = Plan is null ? new() : PlanTraversal.WithPaths(Plan.Pair.Plan.Root, n => n.Children).ToDictionary(n => n.Path, n => n.Node);
        Answers = value?.Options.Select(option => new PracticeAnswerViewModel(option, option.Id == Draft, () =>
        {
            if (ReferenceEquals(Current, value)) SelectedAnswer = option.Id;
        })).ToArray() ?? [];
        Refresh();
    }
    private static CombinedAnalysisResult Result(PracticeNode plan) => new(new(new() { StatementIndex = 1, StatementType = "SELECT" }, new(1, plan.ToPlanNode())), [], []) { IsOffline = true };
    /// <summary>A mintaterv saját csomópontját stabil faútvonalként rögzíti válaszpiszkozatnak.</summary>
    public void ChooseNode(PlanNode node)
    {
        if (!IsNodeQuestion || Locked) return;
        var path = _nodes.FirstOrDefault(pair => ReferenceEquals(pair.Value, node)).Key;
        if (path is null) return;
        _drafts[Current!.Id] = path;
        Refresh();
    }
    /// <summary>A piszkozatot a pontozási szabályokat kezelő PracticeSessionnek adja át.</summary>
    public void Submit()
    {
        if (!CanSubmit) return;
        Session.Submit(Current!.Id, Draft!);
        Refresh();
    }
    /// <summary>Segítséget kér a munkamenettől, amely ezt a későbbi értékelésben is nyilvántartja.</summary>
    public void Hint()
    {
        if (!CanHint || Current is null) return;
        Session.RequestHint(Current.Id);
        Refresh();
    }
    /// <summary>A szomszédos feladatra lép, ha az még a feladatsoron belül van.</summary>
    public void Move(int direction)
    {
        int next = Index + direction;
        if (next >= 0 && next < Session.Exercises.Count) Current = Session.Exercises[next];
    }
    /// <summary>Körbejárva megkeresi a következő olyan feladatot, amelyhez még nincs rögzített első válasz.</summary>
    public void MoveToUnanswered()
    {
        for (int offset = 1; offset <= Session.Exercises.Count; offset++)
        {
            var next = Session.Exercises[(Index + offset) % Session.Exercises.Count];
            if (Session.First(next.Id) is null) { Current = next; return; }
        }
    }
    /// <summary>Lezárja a feladatsort és az első válaszokból összeállítja a részletes értékelést.</summary>
    public void Finish()
    {
        if (!CanFinish) return;
        Session.Finish();
        Results = Session.Exercises.Select(q =>
        {
            var first = Session.First(q.Id)!;
            return new PracticeResultItem(q.Title + (first.Correct ? " — elsőre helyes" : " — érdemes átismételni"),
                "Első válasz: " + AnswerLabel(q, first.Answer) + (first.UsedHint ? " (segítséggel)" : ""),
                "Helyes válasz: " + AnswerLabel(q, q.Answer), q.Explanation,
                !first.Correct && q.Kind == "choice" ? "Miért nem jó az első választás? " + q.Options.Single(o => o.Id == first.Answer).Feedback : "", q.ArticleId);
        }).ToArray();
        Refresh();
    }
    /// <summary>A válasz belső azonosítóját feliratként értelmezhető szövegre alakítja.</summary>
    private static string AnswerLabel(PracticeExercise q, string answer)
    {
        if (q.Kind == "choice") return q.Options.Single(o => o.Id == answer).Text;
        var node = PlanTraversal.WithPaths(q.Plan, n => n.Children).Single(n => n.Path == answer).Node;
        return node.NodeType + (node.RelationName is null ? "" : " • " + node.RelationName);
    }
    // Egy válasz több összetartozó feliratot és engedélyezési feltételt változtat meg.
    private void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed record PracticeResultItem(string Title, string FirstAnswer, string CorrectAnswer, string Explanation, string Feedback, string ArticleId);

public sealed partial class PracticeAnswerViewModel(PracticeOption option, bool selected, Action select) : ObservableObject
{
    public string Id => option.Id;
    public string Text => option.Text;
    [ObservableProperty] private bool _isSelected = selected;
    partial void OnIsSelectedChanged(bool value)
    {
        if (value) select();
    }
}
