using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using Xunit;
using System.IO;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class QuickHistoryViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "quick-history-tests", Guid.NewGuid().ToString("N"));
    private readonly UserSettingsService _settings;
    private readonly AnalysisHistoryService _history = new();
    private string HistoryDirectory => Path.Combine(_root, "history");
    public QuickHistoryViewModelTests() => _settings = new(Path.Combine(_root, "settings.json"));

    [Fact]
    public async Task AutosaveDisabled_DoesNotWriteOrReopen()
    {
        await SaveSettingsAsync(automatic: false, sources: true);
        var model = NewModel();
        int opened = 0;
        model.Configure(_ => Entry(), _ => opened++, _ => Task.CompletedTask, _ => Task.FromResult(true));
        await model.RecordAnalysisAsync(_ => Entry("select 1"));
        Assert.Empty((await _history.LoadAllAsync(HistoryDirectory)).Entries);
        Assert.Equal(0, opened);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task Autosave_UsesSettingsAndStripsSources()
    {
        await SaveSettingsAsync(automatic: true, sources: false);
        var model = NewModel();
        model.IncludeSources = true; // A kézi felülbírálás nem befolyásolhatja az automatikus mentést.
        await model.RecordAnalysisAsync(_ => Entry("select secret from private_table"));
        var saved = Assert.Single((await _history.LoadAllAsync(HistoryDirectory)).Entries).Entry;
        Assert.Null(saved.SqlText);
        Assert.Null(saved.ExplainJson);
        Assert.True(model.AutomaticSaving);
    }

    [Fact]
    public async Task QueuedAutosaves_CaptureBeforeWaitingAndKeepEveryAnalysis()
    {
        await SaveSettingsAsync(automatic: true, sources: true);
        await _history.SaveAsync(Entry("old"), HistoryDirectory);
        var model = NewModel();
        await model.LoadAsync();
        var entered = new TaskCompletionSource<bool>();
        var allowDelete = new TaskCompletionSource<bool>();
        model.Configure(_ => null, _ => { }, _ => Task.CompletedTask, async _ => { entered.SetResult(true); return await allowDelete.Task; });
        var deleting = model.DeleteAllAsync();
        await entered.Task;
        string sql = "select 1";
        var firstSave = model.RecordAnalysisAsync(_ => Entry(sql));
        sql = "select 2";
        var secondSave = model.RecordAnalysisAsync(_ => Entry(sql));
        sql = "select 3";
        allowDelete.SetResult(true);
        await Task.WhenAll(deleting, firstSave, secondSave);
        var saved = await _history.LoadAllAsync(HistoryDirectory);
        Assert.Equal(new[] { "select 1", "select 2" }, saved.Entries.Select(x => x.Entry.SqlText).OrderBy(x => x).ToArray());
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task DeleteAll_DeletesOnlyFilesIncludedInConfirmation()
    {
        await SaveSettingsAsync();
        await _history.SaveAsync(Entry("old"), HistoryDirectory);
        var model = NewModel();
        HistoryDeleteRequest? confirmation = null;
        model.Configure(_ => null, _ => { }, _ => Task.CompletedTask, async request =>
        {
            confirmation = request;
            await _history.SaveAsync(Entry("arrived during confirmation"), HistoryDirectory);
            return true;
        });
        await model.DeleteAllAsync();
        Assert.NotNull(confirmation);
        Assert.Equal(HistoryDirectory, confirmation.Directory);
        Assert.Single(confirmation.Entries);
        var remaining = Assert.Single((await _history.LoadAllAsync(HistoryDirectory)).Entries);
        Assert.Equal("arrived during confirmation", remaining.Entry.SqlText);
        Assert.Single(model.Entries);
    }

    [Fact]
    public async Task DeleteSelected_RejectsFileWhoseIdentityChanged()
    {
        await SaveSettingsAsync();
        await _history.SaveAsync(Entry("old"), HistoryDirectory);
        var model = NewModel();
        await model.LoadAsync();
        var selected = model.SelectedEntry!;
        model.Configure(_ => null, _ => { }, _ => Task.CompletedTask, async _ =>
        {
            string replacement = await _history.SaveAsync(Entry("replacement"), HistoryDirectory);
            File.Move(replacement, selected.FilePath, overwrite: true);
            return true;
        });
        await model.DeleteSelectedAsync();
        Assert.True(File.Exists(selected.FilePath));
        Assert.Contains("megváltozott", model.ErrorMessage);
    }

    [Fact]
    public async Task OpenAndRefresh_DoNotAutosaveAndDeliverSnapshotOnly()
    {
        await SaveSettingsAsync(automatic: true, sources: true);
        var entry = Entry("select 42");
        await _history.SaveAsync(entry, HistoryDirectory);
        var model = NewModel();
        int captures = 0;
        AnalysisHistoryEntry? opened = null;
        model.Configure(_ => { captures++; return Entry(); }, value => opened = value, _ => Task.CompletedTask, _ => Task.FromResult(false));
        await model.LoadAsync();
        await model.OpenSelectedAsync();
        await model.LoadAsync();
        Assert.NotNull(opened);
        Assert.Equal(entry.Id, opened.Id);
        Assert.Equal(0, captures);
        Assert.Single((await _history.LoadAllAsync(HistoryDirectory)).Entries);
    }

    [Fact]
    public async Task ReloadSettings_UpdatesPreferencesAndDirectory()
    {
        await SaveSettingsAsync(automatic: false, sources: false);
        var model = NewModel();
        await model.LoadAsync();
        string newDirectory = Path.Combine(_root, "other-history");
        await _settings.SaveAsync(new() { HistoryDirectory = newDirectory, SaveAnalysisHistory = true, IncludeSourceFiles = true });
        await model.ReloadSettingsAsync();
        Assert.True(model.AutomaticSaving);
        Assert.True(model.IncludeSources);
        Assert.Equal(newDirectory, model.Directory);
    }

    [Fact]
    public async Task ManualSave_RespectsCheckboxWhenAutosaveDisabled()
    {
        await SaveSettingsAsync(automatic: false, sources: false);
        var model = NewModel();
        await model.LoadAsync();
        model.IncludeSources = true;
        model.Configure(sources => Entry(sources ? "select 99" : null), _ => { }, _ => Task.CompletedTask, _ => Task.FromResult(false));
        await model.SaveCurrentAsync();
        Assert.Equal("select 99", Assert.Single((await _history.LoadAllAsync(HistoryDirectory)).Entries).Entry.SqlText);
    }

    [Fact]
    public async Task FailedReload_PreservesDisplayedEntriesAndReportsError()
    {
        await SaveSettingsAsync();
        await _history.SaveAsync(Entry(), HistoryDirectory);
        var model = NewModel();
        await model.LoadAsync();
        await File.WriteAllTextAsync(Path.Combine(_root, "settings.json"), "not json");
        await model.ReloadSettingsAsync();
        Assert.Single(model.Entries);
        Assert.NotEmpty(model.ErrorMessage);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task SavingUpdatesTheLoadedListWithoutReopeningOldFiles()
    {
        await SaveSettingsAsync(automatic: true, sources: true);
        string oldPath = await _history.SaveAsync(Entry("old"), HistoryDirectory);
        var model = NewModel();
        await model.LoadAsync();
        var old = model.SelectedEntry;
        await File.WriteAllTextAsync(oldPath, "damaged externally");
        var entry = Entry("new");
        await model.RecordAnalysisAsync(_ => entry);
        Assert.Equal(2, model.Entries.Count);
        Assert.Same(old, model.SelectedEntry);
        Assert.Same(entry, model.Entries[0].Entry);
        Assert.Empty(model.Errors);
        await model.LoadAsync();
        Assert.Single(model.Entries);
        Assert.Single(model.Errors);
    }

    private QuickHistoryViewModel NewModel() => new(_settings, _history);
    private Task SaveSettingsAsync(bool automatic = false, bool sources = true) => _settings.SaveAsync(new UserSettings
    {
        HistoryDirectory = HistoryDirectory,
        SaveAnalysisHistory = automatic,
        IncludeSourceFiles = sources
    });
    private static AnalysisHistoryEntry Entry(string? sql = null) => new()
    {
        StatementIndex = 1,
        PlanIndex = 1,
        SqlText = sql,
        ExplainJson = sql is null ? null : "[{\"Plan\":{\"Node Type\":\"Result\"}}]"
    };
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
}
