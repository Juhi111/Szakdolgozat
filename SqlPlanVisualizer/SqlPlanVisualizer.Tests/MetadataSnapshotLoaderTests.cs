using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class MetadataSnapshotLoaderTests
{
    [Fact]
    public async Task DuplicateRequestsAndPartialFailuresKeepResolvedBindings()
    {
        var reader = new Reader();
        var source = new DatabaseConnectionOptions { Schema = "lab" };
        var snapshot = await MetadataSnapshotLoader.LoadAsync(reader, source, "",
            [new(null, "customers"), new("lab", "customers"), new(null, "customers"), new("lab", "missing")], default);

        Assert.Equal(3, reader.Calls);
        var table = Assert.Single(snapshot.Tables);
        Assert.Contains(new DatabaseTableReference(null, "customers"), table.ResolvedReferences);
        Assert.Contains(new DatabaseTableReference("lab", "customers"), table.ResolvedReferences);
        Assert.True(snapshot.HasMissingTables);
        Assert.Single(snapshot.Errors);
        Assert.Null(await snapshot.GetTableAsync(source, "", new("lab", "missing")));
    }

    [Fact]
    public async Task CancelledLoadsDoNotReadTables()
    {
        var reader = new Reader();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MetadataSnapshotLoader.LoadAsync(reader, new(), "",
            [new("lab", "customers")], new CancellationToken(true)));
        Assert.Equal(0, reader.Calls);
    }

    private sealed class Reader : IDatabaseIndexMetadataService
    {
        public int Calls { get; private set; }
        public Task<DatabaseTableMetadata?> GetTableAsync(DatabaseConnectionOptions options, string password, DatabaseTableReference table, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (table.Table == "missing") throw new TimeoutException();
            return Task.FromResult<DatabaseTableMetadata?>(RelationalRewriteTests.Table("customers"));
        }
    }
}
