using System.Text;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using Xunit;

namespace SqlPlanVisualizer.Tests.FileSystemTests;

public sealed class AtomicFileWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "sqlplan-atomic-" + Guid.NewGuid().ToString("N"));
    private string Target => Path.Combine(_directory, "result.txt");
    public AtomicFileWriterTests() => Directory.CreateDirectory(_directory);
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task ReplacesTargetOnlyAfterSuccessfulWritingAndUsesUtf8WithoutBom()
    {
        await File.WriteAllTextAsync(Target, "régi tartalom");
        await AtomicFileWriter.WriteAsync(Target, async (stream, token) =>
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes("új tartalom"), token);
            Assert.Equal("régi tartalom", await File.ReadAllTextAsync(Target, token));
        }, overwrite: true);
        Assert.Equal("új tartalom", await File.ReadAllTextAsync(Target));
        AssertOnlyTarget();

        await AtomicFileWriter.WriteTextAsync(Target, "árvíztűrő tükörfúrógép", overwrite: true);
        Assert.Equal(Encoding.UTF8.GetBytes("árvíztűrő tükörfúrógép"), await File.ReadAllBytesAsync(Target));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task FailedWriterPreservesOldTargetAndCleansUpPartialOutput()
    {
        await File.WriteAllTextAsync(Target, "eredeti");
        var failure = new InvalidOperationException("Sikertelen tartalomkészítés.");
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => AtomicFileWriter.WriteAsync(Target, async (stream, token) =>
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes("félkész"), token);
            throw failure;
        }, overwrite: true));
        Assert.Same(failure, actual);
        Assert.Equal("eredeti", await File.ReadAllTextAsync(Target));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task CancelledBeforeWritingDoesNotCallWriterOrCreateAnyFile()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        bool called = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AtomicFileWriter.WriteAsync(Target, (_, _) =>
        {
            called = true;
            return Task.CompletedTask;
        }, overwrite: true, cancellation.Token));
        Assert.False(called);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task CancellationAfterWriterReturnsStillPreservesOldTarget()
    {
        await File.WriteAllTextAsync(Target, "eredeti");
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AtomicFileWriter.WriteAsync(Target, async (stream, _) =>
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes("új tartalom"));
            cancellation.Cancel();
        }, overwrite: true, cancellation.Token));
        Assert.Equal("eredeti", await File.ReadAllTextAsync(Target));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task ExistingHistoryStyleDestinationIsNotOverwrittenWithoutPermission()
    {
        await File.WriteAllTextAsync(Target, "eredeti");
        await Assert.ThrowsAsync<IOException>(() => AtomicFileWriter.WriteTextAsync(Target, "új", overwrite: false));
        Assert.Equal("eredeti", await File.ReadAllTextAsync(Target));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task FailedCommitCleansUpItsTemporaryFile()
    {
        Directory.CreateDirectory(Target);
        var failure = await Record.ExceptionAsync(() => AtomicFileWriter.WriteTextAsync(Target, "új", overwrite: true));
        Assert.True(failure is IOException or UnauthorizedAccessException);
        Assert.True(Directory.Exists(Target));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task MissingParentDirectoryIsNotCreatedByTheWriter()
    {
        string missing = Path.Combine(_directory, "missing");
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => AtomicFileWriter.WriteTextAsync(Path.Combine(missing, "result.txt"), "új", overwrite: true));
        Assert.False(Directory.Exists(missing));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void SynchronousDocumentFailurePreservesTargetAndItsOriginalException()
    {
        File.WriteAllText(Target, "eredeti");
        var failure = new InvalidOperationException("Sikertelen dokumentumkészítés.");
        var actual = Assert.Throws<InvalidOperationException>(() => AtomicFileWriter.Write(Target, stream =>
        {
            stream.Write(Encoding.UTF8.GetBytes("félkész"));
            throw failure;
        }, overwrite: true));
        Assert.Same(failure, actual);
        Assert.Equal("eredeti", File.ReadAllText(Target));
        AssertOnlyTarget();
    }

    [Fact]
    public void SynchronousDocumentWriterCommitsClosedOutput()
    {
        AtomicFileWriter.Write(Target, stream => stream.Write(Encoding.UTF8.GetBytes("kész dokumentum")), overwrite: true);
        Assert.Equal("kész dokumentum", File.ReadAllText(Target));
        AssertOnlyTarget();
    }

    private void AssertOnlyTarget() => Assert.Equal(Target, Assert.Single(Directory.GetFiles(_directory)));
}
