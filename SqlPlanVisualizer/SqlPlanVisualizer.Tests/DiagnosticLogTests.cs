using SqlPlanVisualizer.Infrastructure.Diagnostics;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class DiagnosticLogTests
{
    [Fact]
    public void Log_ContainsTechnicalTypeButNoExceptionMessagesOrData()
    {
        string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var error = new InvalidOperationException("Password=secret; SELECT private", new Exception("another-secret"));
            error.Data["connection"] = "Username=admin;Password=secret";
            new DiagnosticLog(folder).Write("Test", error);
            string content = File.ReadAllText(Assert.Single(Directory.GetFiles(folder)));
            Assert.Contains("InvalidOperationException", content);
            Assert.DoesNotContain("secret", content);
            Assert.DoesNotContain("SELECT", content);
            Assert.DoesNotContain("Username", content);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void UnwritablePath_DoesNotReplaceOriginalError()
    {
        string file = Path.GetTempFileName();
        try
        {
            new DiagnosticLog(file).Write("Test", new Exception("private"));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Retention_DeletesOnlyOldDiagnosticFiles()
    {
        string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "diagnostic-2000-01-01.jsonl"), "old");
            File.WriteAllText(Path.Combine(folder, "history.json"), "keep");
            new DiagnosticLog(folder).Write("Test", new Exception());
            Assert.False(File.Exists(Path.Combine(folder, "diagnostic-2000-01-01.jsonl")));
            Assert.True(File.Exists(Path.Combine(folder, "history.json")));
        }
        finally { Directory.Delete(folder, true); }
    }
}
