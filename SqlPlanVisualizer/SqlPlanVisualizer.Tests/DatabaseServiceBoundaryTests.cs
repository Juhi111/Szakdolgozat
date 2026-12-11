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
    public async Task NestedReadTimeout_IsReportedAsTimeoutWithoutExposingTechnicalMessages()
    {
        var original = new NpgsqlException("secret SQL", new IOException("secret host", new TimeoutException("secret password")));
        var service = DatabaseServiceBoundary.ForConnection(new FailingConnection(original));

        var error = await Assert.ThrowsAsync<DatabaseOperationException>(() => service.TestConnectionAsync(new(), ""));

        Assert.True(error.TimedOut);
        Assert.Contains("időkorlát", error.Message);
        Assert.DoesNotContain("secret", error.Message);
        Assert.Same(original, error.InnerException);
    }

    [Fact]
    public void MeasurementPhase_IsIncludedAndAnIoFailureIsNotLabeledAsTimeout()
    {
        var original = new NpgsqlException("secret SQL", new IOException("secret host"));

        var error = DatabaseServiceBoundary.CreateError(original, "Az eredményegyezés ellenőrzése");

        Assert.False(error.TimedOut);
        Assert.Null(error.SqlState);
        Assert.StartsWith("Az eredményegyezés ellenőrzése:", error.Message);
        Assert.Contains("kapcsolati hiba", error.Message);
        Assert.DoesNotContain("secret", error.Message);
        Assert.Same(original, error.InnerException);
    }

    [Fact]
    public void WrappedDatabaseError_PreservesTheFirstCodeAndTimeoutClassification()
    {
        var inner = new PostgresException("secret inner", "ERROR", "ERROR", "42501");
        var known = new DatabaseOperationException("secret wrapper", "42P01", true, inner);
        var original = new NpgsqlException("secret outer", known);

        var error = DatabaseServiceBoundary.CreateError(original, "A javasolt SQL mérése");

        Assert.True(error.TimedOut);
        Assert.Equal("42P01", error.SqlState);
        Assert.StartsWith("A javasolt SQL mérése", error.Message);
        Assert.Contains("időkorlát", error.Message);
        Assert.DoesNotContain("secret", error.Message);
        Assert.Same(original, error.InnerException);
    }

    [Theory]
    [InlineData("57014", true, "szerveroldali megszakítás")]
    [InlineData("55P03", false, "zárolás")]
    public void NestedServerError_PreservesItsCodeAndExplainsTheFailure(string state, bool timedOut, string expectedMessage)
    {
        var original = new NpgsqlException("secret outer", new PostgresException("secret inner", "ERROR", "ERROR", state));

        var error = DatabaseServiceBoundary.CreateError(original, "Az eredményegyezés ellenőrzése");

        Assert.Equal(state, error.SqlState);
        Assert.Equal(timedOut, error.TimedOut);
        Assert.Contains(expectedMessage, error.Message);
        Assert.DoesNotContain("secret", error.Message);
        Assert.Same(original, error.InnerException);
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

    [Fact]
    public async Task DirectCancellation_PreservesTheOriginalException()
    {
        var original = new OperationCanceledException("cancelled");
        var service = DatabaseServiceBoundary.ForConnection(new FailingConnection(original));

        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => service.TestConnectionAsync(new(), ""));

        Assert.Same(original, error);
    }

    private sealed class FailingConnection(Exception error) : IDatabaseConnectionService
    {
        public Task<DatabaseConnectionInfo> TestConnectionAsync(DatabaseConnectionOptions options, string password, CancellationToken cancellationToken = default) => Task.FromException<DatabaseConnectionInfo>(error);
    }
}
