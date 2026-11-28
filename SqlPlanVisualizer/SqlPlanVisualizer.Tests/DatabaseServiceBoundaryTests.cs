using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class DatabaseServiceBoundaryTests
{
    [Fact]
    public async Task ServerError_PreservesCodeWithoutExposingSqlOrPassword()
    {
        var original = new PostgresException("secret SQL and password", "ERROR", "ERROR", "42P01");
        var service = DatabaseServiceBoundary.ForConnection(new FailingConnection(original));
        var error = await Assert.ThrowsAsync<DatabaseOperationException>(() => service.TestConnectionAsync(new(), "secret"));
        Assert.Equal("42P01", error.SqlState);
        Assert.DoesNotContain("secret", error.Message);
        Assert.Same(original, error.InnerException);
        Assert.Same(service, DatabaseServiceBoundary.ForConnection(service));
    }

    [Fact]
    public async Task Timeout_IsReportedAsTimeout()
    {
        var service = DatabaseServiceBoundary.ForConnection(new FailingConnection(new NpgsqlException("network", new TimeoutException())));
        var error = await Assert.ThrowsAsync<DatabaseOperationException>(() => service.TestConnectionAsync(new(), ""));
        Assert.True(error.TimedOut);
    }

    [Fact]
    public async Task Cancellation_IsNotConvertedIntoDatabaseFailure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var service = DatabaseServiceBoundary.ForConnection(new FailingConnection(new NpgsqlException("cancelled")));
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.TestConnectionAsync(new(), "", cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    private sealed class FailingConnection(Exception error) : IDatabaseConnectionService
    {
        public Task<DatabaseConnectionInfo> TestConnectionAsync(DatabaseConnectionOptions options, string password, CancellationToken cancellationToken = default) => Task.FromException<DatabaseConnectionInfo>(error);
    }
}
