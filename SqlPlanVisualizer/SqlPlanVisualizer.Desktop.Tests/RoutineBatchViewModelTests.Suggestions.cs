using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineParameterSuggestionViewModelTests
{
    [Fact]
    public async Task WholeSuggestionInvalidatesInputsOnceAndManualEditsStillInvalidateImmediately()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [new("p_id", "integer"), new("p_day", "date")];
        f.Service.SuggestedValues = new([new("Adatból", ["7", "'2024-01-01'"])], "");
        await f.PrepareAsync();
        var item = Assert.Single(f.Vm.Items);
        long revision = item.Revision;

        await f.Vm.SuggestTestCasesAsync(item);

        Assert.Equal(revision + 1, item.Revision);
        Assert.True(item.InputsReady);
        Assert.Single(item.Cases);
        item.Cases[0].Parameters[0].SqlValue = "8";
        Assert.Equal(revision + 2, item.Revision);
        Assert.False(item.HasReport);
        Assert.False(item.CanSaveVerified);
    }

    [Fact]
    public async Task AutomaticFillRejectsAConflictingSuggestionWithoutAddingAnotherCase()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [new("p_id", "integer"), new("p_day", "date")];
        f.Service.SuggestedValues = new([new("Adatból", ["7", "'2024-01-01'"])], "");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42", ""]);
        await f.Vm.ReviewAsync();
        var item = Assert.Single(f.Vm.Items);
        Assert.True(Assert.Single(f.Service.Suggestions).PreserveExisting);
        Assert.Single(item.Cases);
        Assert.Equal("42", item.Cases[0].Parameters[0].SqlValue);
        Assert.Contains("megtartásával", item.Status);
        Assert.Empty(f.Service.Tests);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    [InlineData(true, 3)]
    public async Task WrongArgumentCountDoesNotChangeTheExistingCase(bool automaticFill, int argumentCount)
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [new("p_id", "integer"), new("p_day", "date")];
        string[] values = ["42", "'2024-01-01'", "99"];
        f.Service.SuggestedValues = new([new("Adatból", values.Take(argumentCount).ToArray())], "");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42", ""]);
        var item = Assert.Single(f.Vm.Items);
        long revision = item.Revision;

        if (automaticFill) await f.Vm.ReviewAsync();
        else await f.Vm.SuggestTestCasesAsync(item);

        Assert.Equal(new[] { "42", "" }, Assert.Single(item.Cases).Parameters.Select(parameter => parameter.SqlValue));
        Assert.Equal(revision, item.Revision);
        Assert.False(item.InputsReady);
        Assert.Empty(f.Service.Tests);
    }

    [Fact]
    public async Task SuggestedValuesAreAddedAsANewCaseWithoutOverwritingInputsOrStartingMeasurement()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.SuggestedValues = new([
            new("First", ["7"]),
            new("Second", ["8"]),
            new("Third", ["9"])], "");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        Assert.True(item.CanSuggestTestCases);
        await WpfTestHelpers.ExecuteAsync(item.SuggestTestCasesCommand);

        var call = Assert.Single(f.Service.Suggestions);
        Assert.Same(item.Plan, call.Plan);
        Assert.Equal("42", Assert.Single(call.Arguments));
        Assert.Equal("source", call.Source.Database);
        Assert.Equal(2, item.Cases.Count);
        Assert.Equal("42", item.Cases[0].Parameters[0].SqlValue);
        Assert.Equal("7", item.Cases[1].Parameters[0].SqlValue);
        Assert.Empty(f.Service.Tests);
        Assert.Equal(0, f.Service.ApplyCalls);
        Assert.Null(item.Report);
        Assert.False(item.CanSaveVerified);
        Assert.False(f.Vm.IsBusy);
        Assert.False(item.HasStatus);
        Assert.False(f.Vm.HasStatus);
        Assert.Equal("", item.TestReadiness);
    }

    [Fact]
    public async Task SuggestingFromUntouchedBlankInputsReplacesOnlyThePlaceholderWithAReadyCase()
    {
        var f = new RoutineWorkspaceFixture();
        await f.PrepareAsync();
        var item = Assert.Single(f.Vm.Items);
        Assert.False(item.InputsReady);
        Assert.True(item.CanSuggestTestCases);
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Equal("7", Assert.Single(item.Cases).Parameters[0].SqlValue);
        Assert.True(item.InputsReady);
        Assert.Empty(f.Service.Tests);
    }

    [Fact]
    public async Task UnverifiedSuggestionIsAcceptedButAnEmptyMeasurementStillBlocksApplying()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.EmptyArguments.Add("7");
        await f.PrepareAsync();
        var item = Assert.Single(f.Vm.Items);

        await f.Vm.SuggestTestCasesAsync(item);

        Assert.Equal("7", Assert.Single(item.Cases).Parameters[0].SqlValue);
        Assert.True(item.CanTest);
        Assert.Null(item.Report);
        Assert.False(item.CanSaveVerified);
        Assert.Empty(f.Service.Tests);
        Assert.Equal("", item.Status);
        Assert.False(f.Vm.HasStatus);

        await f.Vm.TestItemAsync(item);
        await item.PrepareDefinitionDisplayAsync();

        Assert.True(Assert.Single(item.Report!.Cases).ResultCheck.BothEmpty);
        Assert.False(item.Report.CanApply);
        Assert.False(item.CanSaveVerified);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task NamedBlankCaseIsUserInputAndIsPreserved()
    {
        var f = new RoutineWorkspaceFixture();
        await f.PrepareAsync();
        var item = Assert.Single(f.Vm.Items);
        item.Cases[0].Name = "Később kitöltendő";
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Equal(2, item.Cases.Count);
        Assert.Equal("Később kitöltendő", item.Cases[0].Name);
        Assert.Equal("", item.Cases[0].Parameters[0].SqlValue);
        Assert.Equal("7", item.Cases[1].Parameters[0].SqlValue);
    }

    [Fact]
    public async Task PartlyFilledCaseIsPreservedAlongsideACompleteSuggestion()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [new("p_id", "integer"), new("p_day", "date")];
        f.Service.SuggestedValues = new([new("Adatból", ["7", "'2024-01-01'"])], "");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42", ""]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Equal(2, item.Cases.Count);
        Assert.Equal(new[] { "42", "" }, item.Cases[0].Parameters.Select(parameter => parameter.SqlValue));
        Assert.Equal(new[] { "7", "'2024-01-01'" }, item.Cases[1].Parameters.Select(parameter => parameter.SqlValue));
        Assert.False(item.InputsReady);
    }

    [Fact]
    public async Task NoSuggestionDoesNotRemoveTheUntouchedBlankPlaceholder()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.SuggestedValues = new([], "Nem találtunk javaslatot.");
        await f.PrepareAsync();
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Equal("", Assert.Single(item.Cases).Parameters[0].SqlValue);
        Assert.Contains("Nem találtunk", item.Status);
    }

    [Fact]
    public async Task AddingSuggestionInvalidatesOldEvidence()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        await item.PrepareDefinitionDisplayAsync();
        Assert.True(item.CanSaveVerified);
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Null(item.Report);

        Assert.False(item.CanSaveVerified);
        Assert.Single(f.Service.Tests);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task RepeatedSuggestedValuesDoNotCreateDuplicateCases()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.SuggestedValues = new([
            new("Already entered", ["42"]),
            new("Incomplete", []),
            new("New", ["7"]),
            new("Duplicate", ["7"])], "Értékek keresése kész.");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Equal(new[] { "42", "7" }, item.Cases.Select(c => c.Parameters[0].SqlValue));
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Equal(2, item.Cases.Count);
        Assert.Contains("már szerepelnek", item.Status);
        Assert.True(f.Vm.HasStatus);
        Assert.Empty(f.Service.Tests);
    }

    [Fact]
    public async Task NoSuggestionKeepsExistingCasesAndReportAndShowsTheReason()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.SuggestedValues = new([], "A megadott időkereten belül nem találtunk használható adatmintát.");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        var report = item.Report;
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Single(item.Cases);
        Assert.Same(report, item.Report);
        Assert.Contains("nem találtunk", item.Status);
        Assert.Equal(item.Status, f.Vm.Status);
        Assert.False(f.Vm.IsBusy);
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("case-name")]
    [InlineData("source")]
    [InlineData("reset")]
    [InlineData("cancel")]
    public async Task LateSuggestionCannotChangeInputsAfterItsContextHasChanged(string change)
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        f.Service.SuggestionReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = f.Vm.SuggestTestCasesAsync(item);
        Assert.True(f.Vm.IsBusy);
        Assert.False(item.CanSuggestTestCases);
        Assert.False(item.CanTest);
        switch (change)
        {
            case "parameter": item.Cases[0].Parameters[0].SqlValue = "19"; break;
            case "case-name": item.Cases[0].Name = "Másik eset"; break;
            case "source": f.SourceSession.Set(new() { Database = "another", Username = "tester" }, ""); f.Vm.RefreshConnection(); break;
            case "reset": f.Vm.Reset(); break;
            case "cancel": f.Vm.Cancel(); break;
        }
        Assert.True(f.Service.LastToken.IsCancellationRequested);
        f.Service.SuggestionReply.SetResult(f.Service.SuggestedValues);
        await running;
        Assert.Single(item.Cases);
        Assert.Equal(change == "parameter" ? "19" : "42", item.Cases[0].Parameters[0].SqlValue);
        Assert.False(f.Vm.IsBusy);
        Assert.Empty(f.Service.Tests);
    }

    [Fact]
    public async Task FailedSuggestionShowsItsReasonAndDoesNotLoseEnteredValues()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        f.Service.SuggestionReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = f.Vm.SuggestTestCasesAsync(item);
        f.Service.SuggestionReply.SetException(new InvalidOperationException("A rutin időközben megváltozott."));
        await running;
        Assert.Single(item.Cases);
        Assert.Equal("42", item.Cases[0].Parameters[0].SqlValue);
        Assert.Contains("megváltozott", item.Status);
        Assert.Equal(item.Status, f.Vm.Status);
        Assert.False(f.Vm.IsBusy);
    }

    [Fact]
    public async Task SuggestionAndManualAddRespectTheMaximumNumberOfCases()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.SuggestedValues = new([
            new("First", ["101"]),
            new("Second", ["102"]),
            new("Third", ["103"])], "");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["1"]);
        var item = Assert.Single(f.Vm.Items);
        for (int i = 2; i <= 19; i++)
        {
            item.AddCase();
            item.Cases[^1].Parameters[0].SqlValue = i.ToString();
        }
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Equal(20, item.Cases.Count);
        Assert.Equal("101", item.Cases[^1].Parameters[0].SqlValue);
        Assert.False(item.CanSuggestTestCases);
        item.AddCase();
        Assert.Equal(20, item.Cases.Count);
        await f.Vm.SuggestTestCasesAsync(item);
        Assert.Single(f.Service.Suggestions);
    }

    [Fact]
    public async Task QueuedSuggestionProgressCannotReplaceTheCompletedFeedback()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        var queued = new QueuedSynchronizationContext();
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(queued);
            Assert.True(f.Vm.SuggestTestCasesAsync(item).IsCompletedSuccessfully);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        string status = item.Status;
        queued.Deliver();
        Assert.Equal(status, item.Status);
        Assert.Equal(status, f.Vm.Status);
        Assert.Equal(2, item.Cases.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProgressDeliveredDuringFinalStatusNotificationCannotReplaceTheOutcome(bool failure)
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, []);
        var item = Assert.Single(f.Vm.Items);
        string outcome = failure ? "A rutin megváltozott." : "Nem találtunk javaslatot.";
        f.Service.SuggestedValues = new([], outcome);
        if (failure) f.Service.SuggestionHandler = _ => Task.FromException<RoutineTestValueSuggestions>(new InvalidOperationException(outcome));
        var queued = new QueuedSynchronizationContext();
        bool delivered = false;
        item.PropertyChanged += (_, args) =>
        {
            if (delivered || args.PropertyName != nameof(item.Status) || item.Status != outcome) return;
            delivered = true;
            // A végső üzenet közzététele közben érkezik meg egy korábban sorba állított állapotjelzés.
            queued.Deliver();
        };
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(queued);
            Assert.True(f.Vm.SuggestTestCasesAsync(item).IsCompletedSuccessfully);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        Assert.True(delivered);
        Assert.Equal(outcome, item.Status);
        Assert.Equal(outcome, f.Vm.Status);
        Assert.False(f.Vm.IsBusy);
        Assert.False(item.IsSuggestingTestCases);
    }


    [Fact]
    public async Task EmptyResultIsNotEnoughToApplyButMatchingNonemptyCaseCanSupplyEvidence()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.EmptyArguments.Add("42");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        Assert.False(item.Report!.CanApply);
        Assert.Contains("találat", item.ReportSummary);
        Assert.DoesNotContain("A rutinmódosítás menthető.", item.ReportSummary);
        var empty = Assert.Single(item.TestResults);
        Assert.NotNull(empty.Benchmark);
        Assert.Same(item.Report.Cases[0].Benchmark, empty.Benchmark);
        Assert.Equal("", empty.TimeChange);
        await item.PrepareDefinitionDisplayAsync();
        Assert.False(item.CanSaveVerified);
        await f.Vm.SuggestTestCasesAsync(item);
        await f.Vm.TestItemAsync(item);
        Assert.Equal(2, item.Report!.Cases.Count);
        Assert.True(item.Report.Cases[0].ResultCheck.BothEmpty);
        Assert.True(item.Report.CanApply);
        await item.PrepareDefinitionDisplayAsync();
        Assert.True(item.CanSaveVerified);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task EmptyParameterlessRoutineDoesNotOfferImpossibleParameterSuggestions()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [];
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, []);
        var item = Assert.Single(f.Vm.Items);
        f.Service.TestReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task running = f.Vm.TestItemAsync(item);
        var report = RoutineWorkflowFake.Result(Assert.Single(f.Service.Tests));
        f.Service.TestReply.SetResult(report with
        {
            Cases = report.Cases.Select(row => row with
            {
                ResultCheck = new(ResultCheckStatus.MatchingRows, "Üres.", 0, 0)
            }).ToArray()
        });
        await running;

        Assert.True(item.Report!.NeedsNonEmptyCase);
        Assert.False(item.CanSuggestNonEmptyCase);
        Assert.False(item.CanSuggestTestCases);
        Assert.Contains("nincs bemeneti paramétere", item.ReportSummary);
        Assert.DoesNotContain("Kérj tesztérték-javaslatot", item.ReportSummary);
        Assert.False(item.CanSaveVerified);
    }
}
