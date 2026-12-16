using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>
/// A ViewModelek közös alaposztálya, amely értesíti a felületet
/// a tulajdonságértékek változásáról.
/// </summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    // A hívó tulajdonság nevét alapértelmezés szerint a fordító adja át.
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
