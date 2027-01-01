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
    private bool _available, _isTesting, _isApplying, _isApplied, _finished, _isSuggestingTestCases;
    private RoutineTestReport? _report;
    private bool _reportMatchesInputs;
    private string _status;
    /// <summary>A tervből elkészíti a változásösszegzést, az első tesztesetet és a rutin saját műveleteit.</summary>
    public RoutineOptimizationItemViewModel(RoutineOptimizationPlan plan, Func<RoutineOptimizationItemViewModel, Task> test,
        Action changed,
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
        AddCaseCommand = new RelayCommand(() =>
        {
            if (CanAddCase) AddCase();
        });
        SuggestTestCasesCommand = new AsyncRelayCommand(() => CanSuggestTestCases ? suggestTestCases?.Invoke(this) ?? Task.CompletedTask : Task.CompletedTask);
        Cases.Add(CreateCase("1. eset"));
    }
    public RoutineDefinitionDisplay? DefinitionDisplay { get; private set; }
    /// <summary>Egyszer készíti el a formázott teljes definíciót és a módosított SELECT-ek kiemelési tartományait.</summary>
    public async Task<RoutineDefinitionDisplay> PrepareDefinitionDisplayAsync()
    {
        if (DefinitionDisplay is null)
        {
            DefinitionDisplay = await Task.Run(() => RoutineDefinitionHighlight.Create(OriginalDefinition, SuggestedDefinition));
            OnPropertyChanged(nameof(DefinitionDisplay));
        }
        return DefinitionDisplay;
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
    public string TestReadiness
    {
        get
        {
            if (IsApplied) return "";
            if (_finished) return "A mentés kimenetelét ellenőrizd az adatbázisban, majd töltsd be újra a rutint.";
            if (!Plan.HasChanges) return "Nincs alkalmazható SQL-módosítás.";
            if (!Plan.CanTest) return Plan.TestBlockReason;
            if (IsSuggestingTestCases) return "Kis adatmintából gyűjtünk tesztértékeket.";
            if (!InputsReady)
            {
                var missingValues = from test in Cases
                                    from parameter in test.Parameters
                                    where string.IsNullOrWhiteSpace(parameter.SqlValue)
                                    select test.Name + " · " + parameter.Label;
                return "Hiányzó tesztérték: " + string.Join(", ", missingValues);
            }
            if (IsTesting) return "A SELECT-ek ellenőrzése és mérése folyamatban van.";
            return "";
        }
    }
    public bool CanSaveVerified => _available && !_finished && !IsApplied && _reportMatchesInputs;
    public bool HasReport => Report is not null;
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
        }
    }
    public bool IsApplied
    {
        get => _isApplied;
        internal set
        {
            _isApplied = value;
            if (value) _isSelectedForSave = false;
            OnPropertyChanged(nameof(IsSelectedForSave));
            OnPropertyChanged(nameof(SummaryStatus));
            OnPropertyChanged();
            OnPropertyChanged(nameof(TestReadiness));
            OnPropertyChanged(nameof(CanSaveVerified));
            OnPropertyChanged(nameof(HasStatus));
        }
    }
    private bool _isSelectedForSave;
    public bool IsSelectedForSave
    {
        get => _isSelectedForSave;
        set
        {
            if (!_available || value && !CanSaveVerified || !SetProperty(ref _isSelectedForSave, value)) return;
            _changed();
        }
    }
    public string SummaryStatus => IsApplied ? "Mentve" : _finished ? "A mentés kimenetele bizonytalan"
        : Report?.CanApply == true ? "Ellenőrizve, menthető" : HasReport ? ReportSummary : Status;
    public bool HasStatus => !IsApplied && !string.IsNullOrWhiteSpace(Status);
    public string Status
    {
        get => _status;
        internal set
        {
            _status = value;
            OnPropertyChanged(nameof(SummaryStatus));
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasStatus));
        }
    }
    // A sikeres teszt csak ugyanahhoz a definícióhoz és tesztparaméterekhez engedélyezhet mentést.
    public RoutineTestReport? Report
    {
        get => _report;
        internal set
        {
            _report = value;
            _reportMatchesInputs = value?.CanApply == true && value.RequestFingerprint ==
                new RoutineTestRequest(Plan.Source.Routine, OriginalDefinition, SuggestedDefinition, SnapshotCases()).Fingerprint;
            _isSelectedForSave = _reportMatchesInputs;
            OnPropertyChanged(nameof(IsSelectedForSave));
            OnPropertyChanged(nameof(SummaryStatus));
            TestResults = value?.Cases.Select(test => new RoutineCaseResultViewModel(test, () => _openPlans?.Invoke(this, test) ?? Task.CompletedTask)).ToArray() ?? [];
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasReport));
            OnPropertyChanged(nameof(CanSaveVerified));
            OnPropertyChanged(nameof(CanSuggestNonEmptyCase));
            OnPropertyChanged(nameof(ReportSummary));
            OnPropertyChanged(nameof(TestResults));
        }
    }
    public string ReportSummary => Report?.Outcome switch
    {
        null => "",
        RoutineTestOutcome.Verified => "A módosított SELECT-ek eredménye minden megadott esetben egyezik, és mindegyikhez van találatot adó teszt. A rutinmódosítás menthető.",
        RoutineTestOutcome.MeasurementIncomplete => "Az eredmények egyeznek, de az ismételt futásidőmérés nem fejeződött be. A rutinmódosítás nem menthető.",
        RoutineTestOutcome.NeedsNonEmptyCase when Plan.Parameters.Count == 0 => "A módosított SELECT-ek között van olyan, amelynél mindkét változat 0 sort adott. Az érintett táblákban nincs adat, vagy a szűrés és a kapcsolás nem hagyott találatot. Ennek a rutinnak nincs bemeneti paramétere; a mentéshez olyan adatokkal is kell mérés, amelyekre a SELECT visszaad sort.",
        RoutineTestOutcome.NeedsNonEmptyCase => "Még nincs minden módosított SELECT-hez találatot adó teszteset. Kérj tesztérték-javaslatot, majd mérj újra. A rutinmódosítás még nem menthető.",
        _ => "Nem minden módosított SELECT ellenőrzése sikerült. A rutinmódosítás nem menthető."
    };
    public IReadOnlyList<RoutineCaseResultViewModel> TestResults { get; private set; } = [];
    public IReadOnlyList<RoutineTestCase> SnapshotCases() => Cases.Select(test => new RoutineTestCase(test.Name, test.Parameters.Select(parameter => parameter.SqlValue).ToArray())).ToArray();
    /// <summary>Új üres tesztesetet vesz fel a korláton belül, és érvényteleníti a korábbi mérést.</summary>
    public void AddCase()
    {
        if (Cases.Count >= RoutineTestRequest.MaximumCases)
        {
            Status = $"Legfeljebb {RoutineTestRequest.MaximumCases} teszteset adható meg. Új esethez törölj egy korábbit.";
            return;
        }
        Cases.Add(CreateCase($"{Cases.Count + 1}. eset"));
        NotifyCaseAvailability();
        InputsChanged();
    }

    /// <summary>A paraméterek szerkesztését és az eset törlését a rutin közös érvénytelenítéséhez köti.</summary>
    private RoutineTestCaseViewModel CreateCase(string name) => new(name, Plan.Parameters, InputsChanged, remove =>
    {
        if (!CanEdit || Cases.Count <= 1) return;
        Cases.Remove(remove);
        NotifyCaseAvailability();
        InputsChanged();
    });

    /// <summary>Csak olyan mintát fogad el, amely megtartja a felhasználó már kitöltött argumentumait.</summary>
    internal bool TryFillMissingValues(RoutineTestCaseViewModel testCase, RoutineSuggestedTestCase suggestion)
    {
        if (!Cases.Contains(testCase) || testCase.Parameters.Count != suggestion.Arguments.Count) return false;
        for (int i = 0; i < testCase.Parameters.Count; i++)
            if (!string.IsNullOrWhiteSpace(testCase.Parameters[i].SqlValue) && testCase.Parameters[i].SqlValue != suggestion.Arguments[i]) return false;
        testCase.SetValues(suggestion.Arguments);
        InvalidateInputs();
        return true;
    }

    /// <summary>Az első még nem szereplő mintát adja hozzá, szükség esetén az üres kezdőeset helyére.</summary>
    internal bool TryAddSuggestedCase(IReadOnlyList<RoutineSuggestedTestCase> suggestions)
    {
        var emptyPlaceholder = Cases.Count == 1 && Cases[0].Name == "1. eset" && Cases[0].Parameters.Count > 0 &&
            Cases[0].Parameters.All(parameter => string.IsNullOrWhiteSpace(parameter.SqlValue)) ? Cases[0] : null;
        foreach (var suggestion in suggestions)
        {
            if (Cases.Count >= RoutineTestRequest.MaximumCases) return false;
            if (suggestion.Arguments.Count != Plan.Parameters.Count ||
                Cases.Any(test => test.Parameters.Select(parameter => parameter.SqlValue).SequenceEqual(suggestion.Arguments))) continue;
            if (emptyPlaceholder is not null) Cases.Remove(emptyPlaceholder);
            var name = string.IsNullOrWhiteSpace(suggestion.Name) ? "Javasolt 1. eset" : suggestion.Name;
            var test = CreateCase(name);
            test.SetValues(suggestion.Arguments);
            Cases.Add(test);
            NotifyCaseAvailability();
            InvalidateInputs();
            return true;
        }
        return false;
    }
    /// <summary>A tesztesetszám változását továbbítja a hozzáadási és törlési gombokhoz.</summary>
    private void NotifyCaseAvailability()
    {
        OnPropertyChanged(nameof(CanRemoveCases));
        OnPropertyChanged(nameof(CanAddCase));
        OnPropertyChanged(nameof(CanSuggestTestCases));
    }
    /// <summary>Kézi szerkesztéskor érvényteleníti a riportot, és a munkamenetnek is jelzi a változást.</summary>
    private void InputsChanged()
    {
        InvalidateInputs();
        _changed();
    }
    /// <summary>Új bemenetverziót nyit; a korábbi mérés többé nem igazolja a mentést.</summary>
    private void InvalidateInputs()
    {
        Revision++;
        InvalidateReport("A tesztesetek megváltoztak. Indíts új tesztet.");
    }
    /// <summary>Eltávolítja a régi riportot és az abból származó menthetőséget.</summary>
    internal void InvalidateReport(string status)
    {
        Report = null;
        if (!IsApplied && !_finished)
        {
            Status = Plan.HasChanges && !Plan.CanTest ? Plan.TestBlockReason : status;
        }
        OnPropertyChanged(nameof(CanTest));
        OnPropertyChanged(nameof(CanSaveVerified));
        OnPropertyChanged(nameof(TestReadiness));
    }
    /// <summary>Bizonytalan mentés után letiltja az ismétlést, amíg a rutint újra nem töltik.</summary>
    internal void MarkFinished()
    {
        _finished = true;
        OnPropertyChanged(nameof(CanSaveVerified));
        OnPropertyChanged(nameof(CanEdit));
    }
    /// <summary>A teljes rutinos munkamenet foglaltságát egyedi szerkesztési és tesztelési feltételekre fordítja.</summary>
    internal void RefreshAvailability(bool available)
    {
        _available = available;
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanTest));
        OnPropertyChanged(nameof(CanPreview));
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

/// <summary>Egy teszteset szerkeszthető neve és argumentumai; a változásokat a rutinelem érvénytelenítéséhez továbbítja.</summary>
public sealed partial class RoutineTestCaseViewModel : ObservableObject
{
    [ObservableProperty] private string _name;
    private readonly Action _changed;
    private bool _settingValues;
    /// <summary>Paraméterenként szerkesztőmodellt készít és beköti a kézi változások jelzését.</summary>
    public RoutineTestCaseViewModel(string name, IReadOnlyList<RoutineInputParameter> parameters, Action changed, Action<RoutineTestCaseViewModel> remove)
    {
        _name = name;
        _changed = changed;
        Parameters = parameters.Select(parameter => new RoutineParameterViewModel(parameter.Name, parameter.SqlType)).ToArray();
        foreach (var parameter in Parameters)
            parameter.PropertyChanged += (_, _) => { if (!_settingValues) _changed(); };
        RemoveCommand = new RelayCommand(() => remove(this));
    }
    // A javaslatot az elem egyetlen bemenetváltozásként érvényteleníti; a kézi szerkesztés azonnal jelez.
    internal void SetValues(IReadOnlyList<string> values)
    {
        _settingValues = true;
        try
        {
            for (int i = 0; i < values.Count; i++) Parameters[i].SqlValue = values[i];
        }
        finally { _settingValues = false; }
    }
    partial void OnNameChanged(string value) => _changed();
    public IReadOnlyList<RoutineParameterViewModel> Parameters { get; }
    public ICommand RemoveCommand { get; }
}
