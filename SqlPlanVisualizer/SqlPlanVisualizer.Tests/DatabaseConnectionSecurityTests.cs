using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models.Database;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class DatabaseConnectionSecurityTests
{
    [Theory]
    [InlineData("localhost", false)]
    [InlineData(" LOCALHOST ", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("127.0.0.2", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("localhost.example.com", true)]
    [InlineData("192.168.1.10", true)]
    [InlineData("db.example.com", true)]
    [InlineData("localhost,db.example.com", true)]
    public void DisabledTls_WarnsExceptForKnownLoopback(string host, bool expected) =>
        Assert.Equal(expected, DatabaseConnectionSecurity.NeedsTlsWarning(new()
        {
            Host = host,
            TlsMode = DatabaseTlsMode.Disable
        }));

    [Fact]
    public void VerifiedTls_DoesNotWarn() => Assert.False(DatabaseConnectionSecurity.NeedsTlsWarning(new() { Host = "db.example.com", TlsMode = DatabaseTlsMode.VerifyFull }));
}
