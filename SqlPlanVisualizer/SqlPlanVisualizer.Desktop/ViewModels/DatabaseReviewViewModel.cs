using System.Windows.Input;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
namespace SqlPlanVisualizer.Desktop.ViewModels;

public sealed class DatabaseReviewViewModel : ViewModelBase
{
    private readonly DatabaseSession? _session;
    private readonly bool _available;
    private readonly IDatabaseReviewService _service;
    private CancellationTokenSource? _cancellation;
    private bool _busy;
    private IndexAssessmentSnapshot? _report;
    private string _status = "A vizsgálat külön indítható. Egy séma legfeljebb 64 táblájának katalógusait, indexeit, kulcsait és tárolt statisztikáit olvassa. Nagy sémán ez időt és szerverterhelést jelenthet. Nem olvassa végig a táblák adatsorait.";
    public string Schema
    {
        get; set;
    }
    public bool IsBusy
    {
        get => _busy; private set
        {
            _busy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStart));
        }
    }
    public bool CanStart => _available && !IsBusy;
    public string Status
    {
        get => _status; private set
        {
            _status = value;
            OnPropertyChanged();
        }
    }
    public IndexAssessmentSnapshot? Report
    {
        get => _report; private set
        {
            _report = value;
            OnPropertyChanged();
        }
    }
    public ICommand StartCommand
    {
        get;
    }
    public ICommand CancelCommand
    {
        get;
    }
    public DatabaseReviewViewModel(DatabaseSession? session, string? schema, IDatabaseReviewService? service = null, bool? available = null)
    {
        _available = available ?? Configuration.FeatureAvailability.GeneralDatabaseReview;
        _session = session;
        _service = service ?? new PostgreSqlDatabaseReviewService();
        Schema = !string.IsNullOrWhiteSpace(schema) ? schema : session?.HasConfiguration == true ? session.GetConnectionDetails().Options.Schema : "public";
        StartCommand = new AsyncRelayCommand(LoadAsync);
        CancelCommand = new AsyncRelayCommand(() => { Cancel(); return Task.CompletedTask; });
    }
    public void Cancel() => _cancellation?.Cancel();
    public async Task LoadAsync()
    {
        if (!CanStart)
            return;
        if (_session?.HasConfiguration != true)
        {
            Status = "Válassz adatbázis-kapcsolatot. A vizsgálat a kiválasztott kapcsolaton fut, nem feltétlenül a betöltött terv adatbázisán.";
            return;
        }
        IsBusy = true;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        _cancellation = cancellation;
        try
        {
            var connection = _session.GetConnectionDetails();
            Status = $"Vizsgálat: {connection.Options.Host}:{connection.Options.Port}/{connection.Options.Database}, séma: {Schema}. A korábbi eredmény a befejezésig megmarad.";
            var report = await _service.ReviewAsync(connection.Options, connection.Password, Schema, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            Report = report;
            Status = "Az általános adatbázis-vizsgálat elkészült. Ez külön vizsgálat, nem az SQL teljesítményértékelése. A forrás és az esetleges korlátok alább láthatók.";
        }
        catch (OperationCanceledException) { Status = "A vizsgálat megszakadt vagy lejárt az időkerete. A korábbi eredmény megmaradt."; }
        catch (Exception ex) { DiagnosticLog.Default.Write("DatabaseReview", ex); Status = "A vizsgálat nem fejeződött be. Ellenőrizd a sémát, a kapcsolatot és a jogosultságokat. A korábbi eredmény megmaradt."; }
        finally { _cancellation = null; IsBusy = false; }
    }
}
