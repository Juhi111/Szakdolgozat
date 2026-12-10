using SqlPlanVisualizer.Core.Visualization;
namespace SqlPlanVisualizer.Core.Practice;

public enum PracticeMode
{
    Guided, Test
}
public sealed record PracticeAttempt(string Answer, bool Correct, bool UsedHint);
public sealed record PracticeTopicResult(string Topic, int Correct, int Answered, int Total);

/// <summary>Memóriában tárolt gyakorlás, adatbázis, fájlok és az alkalmazás elemzési állapota nélkül.</summary>
public sealed class PracticeSession
{
    private readonly Dictionary<string, PracticeAttempt> _first = new();
    private readonly Dictionary<string, PracticeAttempt> _latest = new();
    private readonly HashSet<string> _hints = new();
    public IReadOnlyList<PracticeExercise> Exercises
    {
        get;
    }
    public PracticeMode Mode
    {
        get;
    }
    public bool IsFinished
    {
        get; private set;
    }
    public int Answered => _first.Count;
    public int Score => _first.Values.Count(a => a.Correct);
    public int UnassistedScore => _first.Values.Count(a => a.Correct && !a.UsedHint);
    public bool CanFinish => Answered == Exercises.Count;
    public PracticeSession(PracticeMode mode, IReadOnlyList<PracticeExercise>? exercises = null)
    {
        Mode = mode;
        Exercises = exercises ?? PracticeCatalog.Load();
        if (Exercises.Count == 0 || Exercises.Select(e => e.Id).Distinct().Count() != Exercises.Count)
            throw new ArgumentException("A feladatsor nem lehet üres vagy ismétlődő.", nameof(exercises));
    }
    private PracticeExercise Get(string id) => Exercises.SingleOrDefault(e => e.Id == id) ?? throw new ArgumentException("Ismeretlen feladat.", nameof(id));
    public PracticeAttempt? Latest(string id) => _latest.GetValueOrDefault(id);
    public PracticeAttempt? First(string id) => _first.GetValueOrDefault(id);
    public bool HasHint(string id) => _hints.Contains(id);
    public string RequestHint(string id)
    {
        var e = Get(id);
        if (Mode != PracticeMode.Guided || IsFinished)
            throw new InvalidOperationException("Ebben a módban nem kérhető segítség.");
        _hints.Add(id);
        return e.Hint;
    }
    public PracticeAttempt Submit(string id, string answer)
    {
        var e = Get(id);
        if (IsFinished || Mode == PracticeMode.Test && _first.ContainsKey(id))
            throw new InvalidOperationException("Ez a válasz már lezárt.");
        bool valid = e.Kind == "node" ? PlanGraph.Build(e.Plan.ToPlanNode()).Nodes.Any(n => n.Path == answer) : e.Options.Any(o => o.Id == answer);
        if (!valid)
            throw new ArgumentException("Válassz érvényes választ vagy csomópontot.", nameof(answer));
        var attempt = new PracticeAttempt(answer, answer == e.Answer, _hints.Contains(id));
        _first.TryAdd(id, attempt);
        _latest[id] = attempt;
        return attempt;
    }
    public string Feedback(string id)
    {
        var e = Get(id);
        if (Mode == PracticeMode.Test && !IsFinished)
            return "Válasz rögzítve. Magyarázat a tudáspróba végén.";
        var answer = Latest(id);
        if (answer is null)
            return "Még nincs rögzített válasz.";
        string detail = e.Kind == "choice" ? e.Options.Single(o => o.Id == answer.Answer).Feedback :
            answer.Correct ? "A megfelelő műveletet jelölted ki." : "Ez a művelet nem a kérdésben keresett csomópont. Nézd meg a megoldásban megnevezett mezőket.";
        return (answer.Correct ? "Helyes válasz. " : "Ezt érdemes újragondolni. ") + detail + "\n\n" + e.Explanation;
    }
    public void Finish()
    {
        if (!CanFinish)
            throw new InvalidOperationException("Minden feladatra adj választ a lezárás előtt.");
        IsFinished = true;
    }
    public IEnumerable<PracticeTopicResult> Topics => Exercises.GroupBy(e => e.Topic).Select(g =>
        new PracticeTopicResult(g.Key, g.Count(e => First(e.Id)?.Correct == true), g.Count(e => First(e.Id) is not null), g.Count()));
}
