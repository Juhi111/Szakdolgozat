using SqlPlanVisualizer.Core.Models.Database;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineSelectionWorkflowTests
{
    [Fact]
    public async Task SearchLimitsNamesAndOnlySelectedDefinitionsArePrepared()
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = Enumerable.Range(1, 205).Select(id => RoutineWorkflowFake.Source((uint)id, "routine_" + id)).ToArray();
        f.Vm.SchemaFilter = " public ";
        f.Vm.NameFilter = " routine ";
        await f.Vm.ScanAsync();
        Assert.Equal(200, f.Vm.Candidates.Count);
        Assert.Equal("public", f.Catalog.LastSchema);
        Assert.Equal("routine", f.Catalog.LastName);
        Assert.All(f.Vm.Candidates, item => Assert.False(item.IsSelected));
        Assert.False(f.Vm.CanPrepareSelected);
        await f.Vm.PrepareSelectedAsync();
        Assert.Equal(0, f.Catalog.DefinitionCalls);
        Assert.Empty(f.Service.Prepared);
        f.Vm.Candidates[2].IsSelected = true;
        await f.Vm.PrepareSelectedAsync();
        Assert.Equal(1, f.Catalog.DefinitionCalls);
        Assert.Equal(3u, Assert.Single(f.Service.Prepared).Routine.Oid);
        Assert.Empty(f.Service.Tests);
        Assert.Empty(f.Service.Suggestions);
        Assert.Empty(f.Service.Applications);
        Assert.Equal(1, f.Vm.Stage);
    }

    [Fact]
    public async Task ChangingCatalogSelectionCannotReuseMeasurementsForThePreviousSelection()
    {
        var f = new RoutineWorkspaceFixture();
        await f.PrepareAsync();
        await f.Vm.ReviewAsync();
        Assert.True(f.Vm.CanSaveSelected);
        f.Vm.Stage = 0;
        f.Vm.Candidates[0].IsSelected = false;
        Assert.Empty(f.Vm.Items);
        Assert.False(f.Vm.CanOpenReview);
        Assert.False(f.Vm.CanOpenSummary);
        Assert.False(f.Vm.CanSaveSelected);
        await f.Vm.SaveSelectedAsync();
        Assert.Empty(f.Service.Applications);
    }

    [Fact]
    public async Task ReviewFillsOnlyMissingValuesAndPreservesTheExistingCase()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [new("p_id", "integer"), new("p_day", "date")];
        f.Service.SuggestedValues = new([new("Suggested", ["42", "'2025-01-01'"])], "");
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42", ""]);
        var item = Assert.Single(f.Vm.Items);
        item.Cases[0].Name = "Saját eset";
        await f.Vm.ReviewAsync();
        Assert.Equal(new[] { "42", "" }, Assert.Single(f.Service.Suggestions).Arguments);
        var test = Assert.Single(Assert.Single(f.Service.Tests).Cases);
        Assert.Equal("Saját eset", test.Name);
        Assert.Equal(new[] { "42", "'2025-01-01'" }, test.Arguments);
        Assert.Single(item.Cases);
        Assert.True(item.CanSaveVerified);
        Assert.Equal(2, f.Vm.Stage);
        Assert.Empty(f.Service.Applications);
        await f.Vm.ReviewAsync();
        Assert.Single(f.Service.Suggestions); // A kész értékeket nem mintázzuk újra.
    }

    [Fact]
    public async Task FailedSuggestionSkipsOnlyThatRoutineAndSaveUsesOnlyCheckedVerifiedResults()
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = Enumerable.Range(1, 3).Select(id => RoutineWorkflowFake.Source((uint)id, "routine_" + id)).ToArray();
        await f.PrepareAsync();
        f.Service.SuggestionHandler = call => Task.FromResult(call.Plan.Source.Routine.Oid == 1
            ? new RoutineTestValueSuggestions([], "Nincs adatminta.") : f.Service.SuggestedValues);
        await f.Vm.ReviewAsync();
        Assert.Equal(new uint[] { 2, 3 }, f.Service.Tests.Select(call => call.Plan.Source.Routine.Oid));
        Assert.False(f.Vm.Items[0].IsSelectedForSave);
        Assert.Contains("Nincs adatminta", f.Vm.Items[0].Status);
        f.Vm.Items[1].IsSelectedForSave = false;
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(3u, Assert.Single(f.Service.Applications).Plan.Source.Routine.Oid);
        Assert.False(f.Vm.Items[1].IsApplied);
        Assert.True(f.Vm.Items[1].CanSaveVerified);
        f.Vm.Items[1].IsSelectedForSave = true;
        f.Vm.Items[1].Cases[0].Parameters[0].SqlValue = "99";
        Assert.False(f.Vm.Items[1].IsSelectedForSave);
        await f.Vm.SaveSelectedAsync();
        Assert.Single(f.Service.Applications);
    }

    [Fact]
    public async Task CancelDuringAutomaticSuggestionKeepsCompletedReportsWithoutStartingMoreMeasurements()
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = Enumerable.Range(1, 3).Select(id => RoutineWorkflowFake.Source((uint)id, "routine_" + id)).ToArray();
        await f.PrepareAsync();
        f.Vm.Items[0].Cases[0].Parameters[0].SqlValue = "42";
        f.Service.SuggestionReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var review = f.Vm.ReviewAsync();
        Assert.Single(f.Service.Tests);
        Assert.Equal(2u, Assert.Single(f.Service.Suggestions).Plan.Source.Routine.Oid);
        f.Vm.Cancel();
        f.Service.SuggestionReply.SetResult(f.Service.SuggestedValues);
        await review;
        Assert.True(f.Vm.Items[0].CanSaveVerified);
        Assert.Null(f.Vm.Items[1].Report);
        Assert.Null(f.Vm.Items[2].Report);
        Assert.Equal("", f.Vm.Items[1].Cases[0].Parameters[0].SqlValue);
        Assert.Single(f.Service.Tests);
        Assert.Single(f.Service.Suggestions);
        Assert.True(f.Vm.CanOpenSummary);
        Assert.False(f.Vm.IsBusy);
    }
}
