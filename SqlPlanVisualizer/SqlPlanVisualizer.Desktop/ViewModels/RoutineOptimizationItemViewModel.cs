using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using CommunityToolkit.Mvvm.Input;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Egy rutin tesztesetei, eredményei és egyszer előkészített definíció-előnézete.</summary>
public sealed class RoutineOptimizationItemViewModel : ObservableObject
{
    private readonly Action _changed;
    private readonly Func<RoutineOptimizationItemViewModel, RoutineCaseTestReport, Task>? _openPlans;
    private bool _available, _isPreviewVisible, _isTesting, _isApplying, _isApplied, _finished, _isSuggestingTestCases;
    private RoutineTestReport? _report;
    private bool _reportMatchesInputs;
    private string _status;
    public RoutineOptimizationItemViewModel(RoutineOptimizationPlan plan, Func<RoutineOptimizationItemViewModel, Task> test,
        Func<RoutineOptimizationItemViewModel, Task> apply, Action changed,
        Func<RoutineOptimizationItemViewModel, RoutineCaseTestReport, Task>? openPlans = null,
        Func<RoutineOptimizationItemViewModel, Task>? suggestTestCases = null)
    {
        Plan = plan;
        ChangeSummary = Changes.SelectMany(change => change.Suggestion.ExplanationSteps)
            .GroupBy(step => step.RuleId, StringComparer.Ordinal).Select(group => group.First() with { OccurrenceCount = group.Sum(step => step.OccurrenceCount) }).ToArray();
        _changed = changed;
        _openPlans = openPlans;
        _status = plan.HasChanges ? plan.CanTest ? "Add meg a tesztértékeket, majd indítsd a SELECT-ek ellenőrzését és mérését." : plan.TestBlockReason : "Nincs alkalmazható átírás.";
        TestCommand = new AsyncRelayCommand(() => test(this));
        ApplyCommand = new AsyncRelayCommand(() => apply(this));
        PreviewCommand = new AsyncRelayCommand(TogglePreviewAsync);
        AddCaseCommand = new RelayCommand(() =>
        {
            if (CanAddCase) AddCase();
        });
        SuggestTestCasesCommand = new AsyncRelayCommand(() => CanSuggestTestCases ? suggestTestCases?.Invoke(this) ?? Task.CompletedTask : Task.CompletedTask);
        AddCase(false);
    }
    public RoutineDefinitionDisplay? DefinitionDisplay { get; private set; }
    private async Task TogglePreviewAsync()
    {
        if (!CanPreview) return;
        if (IsPreviewVisible) { IsPreviewVisible = false; return; }
        long revision = Revision;
        if (DefinitionDisplay is null)
        {
            DefinitionDisplay = await Task.Run(() => RoutineDefinitionHighlight.Create(OriginalDefinition, SuggestedDefinition));
            OnPropertyChanged(nameof(DefinitionDisplay));
        }
        if (CanPreview && Revision == revision) IsPreviewVisible = true;
    }

    public RoutineOptimizationPlan Plan { get; }
    public string Title => Plan.Source.Routine.Signature;
    public string ListTitle => $"{Plan.Source.Routine.Schema}.{Plan.Source.Routine.Name}";
    public string TestabilityLabel => Plan.HasChanges && Plan.CanTest ? "Tesztelhető" : "Nem tesztelhető";
    public string OriginalDefinition => Plan.Source.Definition;
    public string SuggestedDefinition => Plan.ReplacementDefinition;
    public string Notices => string.Join("\n", Plan.Notices);
    public IReadOnlyList<RoutineSqlChange> Changes => Plan.Changes;
    public IReadOnlyList<SqlRewriteExplanation> ChangeSummary { get; }
    public ObservableCollection<RoutineTestCaseViewModel> Cases { get; } = [];
    public ICommand TestCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand PreviewCommand { get; }
    public ICommand AddCaseCommand { get; }
    public ICommand SuggestTestCasesCommand { get; }
    public long Revision { get; private set; }
    public bool CanRemoveCases => Cases.Count > 1;
    public bool InputsReady => Cases.Count > 0 && Cases.All(test => test.Parameters.All(parameter => !string.IsNullOrWhiteSpace(parameter.SqlValue)));
    public bool IsFinished => _finished || IsApplied;
    public bool CanEdit => _available && !IsFinished;
    public bool CanAddCase => CanEdit && Cases.Count < RoutineTestRequest.MaximumCases;
    public bool CanSuggestTestCases => CanAddCase && Plan.CanTest && Plan.Parameters.Count > 0;
    public bool CanSuggestNonEmptyCase => Report?.NeedsNonEmptyCase == true && Plan.Parameters.Count > 0;
    public bool CanTest => CanEdit && Plan.CanTest && Plan.HasChanges && InputsReady;
    public bool CanPreview => _available && Plan.HasChanges;
    public string TestReadiness => IsApplied ? ""
        : _finished ? "A mentés kimenetelét ellenőrizd az adatbázisban, majd töltsd be újra a rutint."
        : !Plan.HasChanges ? "Nincs alkalmazható SQL-módosítás."
        : !Plan.CanTest ? Plan.TestBlockReason
        : IsSuggestingTestCases ? "Kis adatmintából gyűjtünk tesztértékeket."
        : !InputsReady ? "Hiányzó tesztérték: " + string.Join(", ", Cases.SelectMany(test => test.Parameters.Where(parameter => string.IsNullOrWhiteSpace(parameter.SqlValue)).Select(parameter => test.Name + " · " + parameter.Label)))
        : IsTesting ? "A SELECT-ek ellenőrzése és mérése folyamatban van."
        : "";
    public bool CanSaveVerified => _available && !_finished && !IsApplied && _reportMatchesInputs;
    public bool CanApply => CanSaveVerified && IsPreviewVisible;
    public bool HasReport => Report is not null;
    public bool IsPreviewVisible
    {
        get => _isPreviewVisible;
        private set
        {
            _isPreviewVisible = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanApply));
        }
    }
    public bool IsSuggestingTestCases
    {
        get => _isSuggestingTestCases;
        internal set
        {
            _isSuggestingTestCases = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TestReadiness));
        }
    }
    public bool IsTesting
    {
        get => _isTesting;
        internal set
        {
            _isTesting = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TestReadiness));
        }
    }
    public bool IsApplying
    {
        get => _isApplying;
        internal set
        {
            _isApplying = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ApplyButtonText));
        }
    }
    public bool IsApplied
    {
        get => _isApplied;
        internal set
        {
            _isApplied = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TestReadiness));
            OnPropertyChanged(nameof(ApplyButtonText));
            OnPropertyChanged(nameof(CanSaveVerified));
            OnPropertyChanged(nameof(CanApply));
            OnPropertyChanged(nameof(HasStatus));
        }
    }
    public string ApplyButtonText => IsApplying ? "Mentés folyamatban…" : IsApplied ? "Módosítás mentve" : "Alkalmazás a forrásadatbázison";
    public bool HasStatus => !IsApplied && !string.IsNullOrWhiteSpace(Status);
    public string Status
    {
        get => _status;
        internal set
        {
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasStatus));
        }
    }
    public RoutineTestReport? Report
    {
        get => _report;
        internal set
        {
            _report = value;
            _reportMatchesInputs = value?.CanApply == true && value.RequestFingerprint ==
                new RoutineTestRequest(Plan.Source.Routine, OriginalDefinition, SuggestedDefinition, SnapshotCases()).Fingerprint;
            TestResults = value?.Cases.Select(test => new RoutineCaseResultViewModel(test, () => _openPlans?.Invoke(this, test) ?? Task.CompletedTask)).ToArray() ?? [];
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasReport));
            OnPropertyChanged(nameof(CanApply));
            OnPropertyChanged(nameof(CanSaveVerified));
            OnPropertyChanged(nameof(CanSuggestNonEmptyCase));
            OnPropertyChanged(nameof(ReportSummary));
            OnPropertyChanged(nameof(TestResults));
        }
    }
    public string ReportSummary => Report is null ? "" : Report.CanApply
        ? "A módosított SELECT-ek eredménye minden megadott esetben egyezik, és mindegyikhez van találatot adó teszt. A rutinmódosítás menthető."
        : Report.Cases.Count > 0 && Report.Cases.All(result => result.ResultsMatch)
            ? !Report.Completed
                ? "Az eredmények egyeznek, de az ismételt futásidőmérés nem fejeződött be. A rutinmódosítás nem menthető."
                : Plan.Parameters.Count == 0
                    ? "A módosított SELECT-ek között van olyan, amelynél mindkét változat 0 sort adott. Az érintett táblákban nincs adat, vagy a szűrés és a kapcsolás nem hagyott találatot. Ennek a rutinnak nincs bemeneti paramétere; a mentéshez olyan adatokkal is kell mérés, amelyekre a SELECT visszaad sort."
                    : "Még nincs minden módosított SELECT-hez találatot adó teszteset. Kérj tesztérték-javaslatot, majd mérj újra. A rutinmódosítás még nem menthető."
            : "Nem minden módosított SELECT ellenőrzése sikerült. A rutinmódosítás nem menthető.";
    public IReadOnlyList<RoutineCaseResultViewModel> TestResults { get; private set; } = [];
    public IReadOnlyList<RoutineTestCase> SnapshotCases() => Cases.Select(test => new RoutineTestCase(test.Name, test.Parameters.Select(parameter => parameter.SqlValue).ToArray())).ToArray();
    public void AddCase(bool notify = true)
    {
        if (Cases.Count >= RoutineTestRequest.MaximumCases)
        {
            Status = $"Legfeljebb {RoutineTestRequest.MaximumCases} teszteset adható meg. Új esethez törölj egy korábbit.";
            return;
        }
        var test = new RoutineTestCaseViewModel($"{Cases.Count + 1}. eset", Plan.Parameters, InputsChanged, remove =>
        {
            if (!CanEdit || Cases.Count <= 1) return;
            Cases.Remove(remove);
            NotifyCaseAvailability();
            InputsChanged();
        });
        Cases.Add(test);
        NotifyCaseAvailability();
        if (notify) InputsChanged();
    }
    internal int AddSuggestedCases(IReadOnlyList<RoutineSuggestedTestCase> suggestions)
    {
        int added = 0;
        var emptyPlaceholder = Cases.Count == 1 && Cases[0].Name == "1. eset" && Cases[0].Parameters.Count > 0 &&
            Cases[0].Parameters.All(parameter => string.IsNullOrWhiteSpace(parameter.SqlValue)) ? Cases[0] : null;
        foreach (var suggestion in suggestions)
        {
            if (Cases.Count >= RoutineTestRequest.MaximumCases) break;
            if (suggestion.Arguments.Count != Plan.Parameters.Count ||
                Cases.Any(test => test.Parameters.Select(parameter => parameter.SqlValue).SequenceEqual(suggestion.Arguments))) continue;
            if (emptyPlaceholder is not null)
            {
                Cases.Remove(emptyPlaceholder);
                emptyPlaceholder = null;
            }
            AddCase(false);
            var test = Cases[^1];
            test.Name = string.IsNullOrWhiteSpace(suggestion.Name) ? $"Javasolt {added + 1}. eset" : suggestion.Name;
            for (int i = 0; i < suggestion.Arguments.Count; i++)
                test.Parameters[i].SqlValue = suggestion.Arguments[i];
            added++;
            break;
        }
        if (added > 0) InputsChanged();
        return added;
    }
    private void NotifyCaseAvailability()
    {
        OnPropertyChanged(nameof(CanRemoveCases));
        OnPropertyChanged(nameof(CanAddCase));
        OnPropertyChanged(nameof(CanSuggestTestCases));
    }
    private void InputsChanged()
    {
        Revision++;
        InvalidateReport("A tesztesetek megváltoztak. Indíts új tesztet.");
        _changed();
    }
    internal void InvalidateReport(string status)
    {
        Report = null;
        if (!IsApplied && !_finished)
        {
            IsPreviewVisible = false;
            Status = Plan.HasChanges && !Plan.CanTest ? Plan.TestBlockReason : status;
        }
        OnPropertyChanged(nameof(CanTest));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanSaveVerified));
        OnPropertyChanged(nameof(TestReadiness));
    }
    internal void MarkFinished()
    {
        _finished = true;
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanSaveVerified));
        OnPropertyChanged(nameof(CanEdit));
    }
    internal void RefreshAvailability(bool available)
    {
        _available = available;
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanTest));
        OnPropertyChanged(nameof(CanPreview));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanSaveVerified));
        OnPropertyChanged(nameof(TestReadiness));
        NotifyCaseAvailability();
    }
}

public sealed class RoutineCaseResultViewModel(RoutineCaseTestReport result, Func<Task>? openPlans = null)
{
    public bool HasPlans => result.Execution is not null;
    public ICommand OpenPlansCommand { get; } = new AsyncRelayCommand(() => openPlans?.Invoke() ?? Task.CompletedTask);
    public string Name => result.Name;
    public string Message => result.Message;
    public QueryBenchmark? Benchmark => result.Benchmark;
    public string TimeChange
    {
        get
        {
            if (result.ResultCheck.BothEmpty) return "";
            if (Benchmark is not { } benchmark) return "";
            if (!benchmark.TryGetChangePercent(out double change))
                return "A futásidők különbsége itt nem értékelhető.";
            return benchmark.IsSmallDifference(change) ? "A mérések alapján nincs egyértelmű különbség."
                : $"Ebben a tesztben {Math.Abs(change):N1}%-kal {(change < 0 ? "rövidebb" : "hosszabb")} futásidő.";
        }
    }
}

public sealed class RoutineTestCaseViewModel : ObservableObject
{
    private string _name;
    private readonly Action _changed;
    public RoutineTestCaseViewModel(string name, IReadOnlyList<RoutineInputParameter> parameters, Action changed, Action<RoutineTestCaseViewModel> remove)
    {
        _name = name;
        _changed = changed;
        Parameters = parameters.Select(parameter => new RoutineParameterViewModel(parameter.Name, parameter.SqlType)).ToArray();
        foreach (var parameter in Parameters)
            parameter.PropertyChanged += (_, _) => _changed();
        RemoveCommand = new RelayCommand(() => remove(this));
    }
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            OnPropertyChanged();
            _changed();
        }
    }
    public IReadOnlyList<RoutineParameterViewModel> Parameters { get; }
    public ICommand RemoveCommand { get; }
}
