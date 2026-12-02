using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;
namespace SqlPlanVisualizer.Desktop.Tests;
public class DatabaseReviewViewModelTests
{
    [Fact]
    public async Task ReviewIsOptInAndFailedRefreshKeepsSnapshot()
    {
        var session = new DatabaseSession();
        session.Set(new()
        {
            Database = "test",
            Schema = "lab",
            Username = "reader"
        }, "");
        var service = new FakeReview();
        var vm = new DatabaseReviewViewModel(session, "other", service, available: true);
        Assert.Equal(0, service.Calls);
        await vm.LoadAsync();
        Assert.Equal("other", service.Schema);
        var report = vm.Report;
        Assert.NotNull(report);
        service.Fail = true;
        await vm.LoadAsync();
        Assert.Same(report, vm.Report);
        Assert.False(vm.IsBusy);
        Assert.Contains("korábbi", vm.Status);
    }
    [Fact]
    public async Task NoConnectionDoesNotCallReviewService()
    {
        var service = new FakeReview();
        var vm = new DatabaseReviewViewModel(null, null, service, available: true);
        await vm.LoadAsync();
        Assert.Equal(0, service.Calls);
    }
    [Fact]
    public async Task DisabledFeatureDoesNotCallServiceEvenWithConnection()
    {
        var session = new DatabaseSession();
        session.Set(new()
        {
            Database = "test",
            Schema = "lab",
            Username = "reader"
        }, "");
        var service = new FakeReview();
        var vm = new DatabaseReviewViewModel(session, "lab", service);
        await vm.LoadAsync();
        Assert.False(vm.CanStart);
        Assert.Equal(0, service.Calls);
    }
    private sealed class FakeReview : IDatabaseReviewService
    {
        public int Calls; public bool Fail; public string? Schema;
        public Task<IndexAssessmentSnapshot> ReviewAsync(DatabaseConnectionOptions options, string password, string schema, CancellationToken cancellationToken = default)
        {
            Calls++;
            Schema = schema;
            return Fail ? Task.FromException<IndexAssessmentSnapshot>(new InvalidOperationException()) : Task.FromResult(new IndexAssessmentSnapshot(DateTimeOffset.Now, "test", [], []));
        }
    }
}
