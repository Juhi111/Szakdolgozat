using CommunityToolkit.Mvvm.ComponentModel;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Olcsó katalógustalálat; definíció és elemzés csak a kijelöltek előkészítésekor készül.</summary>
public sealed class RoutineSelectionViewModel(DatabaseRoutine routine, Func<bool> canSelect, Action changed) : ObservableObject
{
    private bool _isSelected;
    public DatabaseRoutine Routine { get; } = routine;
    public string Title => $"{Routine.Schema}.{Routine.Name}";
    public bool IsSelected
    {
        get => _isSelected;
        set { if (canSelect() && SetProperty(ref _isSelected, value)) changed(); }
    }
}
