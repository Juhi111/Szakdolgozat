using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private int _experimentalRevision;
    public ExperimentalRewriteViewModel? Experimental { get; private set; }
    public bool HasExperimental => Experimental is { HasOptions: true } or { HasWildcardAdvice: true };

    /// <summary>Érvényteleníti az opcionális átírási panelt és a korábban bekötött visszahívását.</summary>
    private void ResetExperimental()
    {
        _experimentalRevision++;
        Experimental = null;
        OnPropertyChanged(nameof(Experimental));
        OnPropertyChanged(nameof(HasExperimental));
    }

    /// <summary>Az aktuális SQL-hez kínál kézzel választható átírásokat; új kártyát csak változatlan munkamenetben fogad el.</summary>
    private void RefreshExperimental(string sql)
    {
        int revision = ++_experimentalRevision;
        int sqlVersion = _sqlVersion;
        long connectionVersion = _databaseSession.Version;
        var automatic = RewriteSuggestions.FirstOrDefault(s => !s.IsAlternative && !s.IsExperimental);
        string original = automatic?.OriginalSql ?? sql;
        ExperimentalRewriteViewModel? panel = null;
        panel = new ExperimentalRewriteViewModel(original, automatic, suggestion =>
        {
            if (revision != _experimentalRevision || sqlVersion != _sqlVersion || connectionVersion != _databaseSession.Version || !ReferenceEquals(Experimental, panel))
                throw new InvalidOperationException("Az SQL vagy a kapcsolat megváltozott. Készíts új SQL-javaslatokat.");
            if (!CanStartAnalysis)
                throw new InvalidOperationException("Várd meg a folyamatban lévő művelet végét.");
            if (RewriteSuggestions.Any(s => s.IsExperimental && s.SuggestedSql == suggestion.SuggestedSql))
                throw new InvalidOperationException("Ez az opcionális változat már szerepel a javaslatok között.");

            int number = RewriteSuggestions.Count(s => s.IsExperimental) + 1;
            suggestion = suggestion with
            {
                VariantNumber = number,
                Title = $"Opcionális változat {number} – " + string.Join(", ", suggestion.ExperimentalChoices.Select(ExperimentalRewriteChoices.Title))
            };
            // Csak az új kártyát adjuk hozzá; a meglévő mérési eredmények és rutinelőnézetek megmaradnak.
            RewriteSuggestions = [.. RewriteSuggestions, suggestion];
            SuggestionCards = [.. SuggestionCards, new QuickOptimizationSuggestionViewModel(suggestion, MeasureAsync, CancelMeasurement, _fileDialogService.SelectSqlSavePath)];
            OnPropertyChanged(nameof(RewriteSuggestions));
            OnPropertyChanged(nameof(HasRewriteSuggestions));
            OnPropertyChanged(nameof(SuggestionCards));
            RefreshAvailability();
            StatusMessage = "Az opcionális SQL-változat elkészült. Nézd át a változást; a mérést külön indíthatod.";
            SelectedScreen = Screen.Suggestions;
        });
        Experimental = panel;
        OnPropertyChanged(nameof(Experimental));
        OnPropertyChanged(nameof(HasExperimental));
    }
}
