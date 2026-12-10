using System.Text;

namespace SqlPlanVisualizer.Infrastructure.FileSystem;

/// <summary>Az új tartalmat a cél mellett készíti el, és csak sikeres írás után cseréli le a célfájlt. Mappát nem hoz létre.</summary>
public static class AtomicFileWriter
{
    public static Task WriteTextAsync(string path, string content, bool overwrite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        return WriteAsync(path, async (stream, token) =>
        {
            await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
            await writer.WriteAsync(content.AsMemory(), token).ConfigureAwait(false);
            await writer.FlushAsync(token).ConfigureAwait(false);
        }, overwrite, cancellationToken);
    }

    public static async Task WriteAsync(string path, Func<Stream, CancellationToken, Task> write, bool overwrite,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        cancellationToken.ThrowIfCancellationRequested();
        var (target, temporary) = Paths(path);
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                await write(stream, cancellationToken).ConfigureAwait(false);
            // Egy megszakítást figyelmen kívül hagyó tartalomkészítő után sem cseréljük le a meglévő fájlt.
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite);
        }
        finally { CleanUp(temporary); }
    }

    public static void Write(string path, Action<Stream> write, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(write);
        var (target, temporary) = Paths(path);
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                write(stream);
            File.Move(temporary, target, overwrite);
        }
        finally { CleanUp(temporary); }
    }

    private static (string Target, string Temporary) Paths(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string target = Path.GetFullPath(path);
        return (target, Path.Combine(Path.GetDirectoryName(target)!, $".sqlplan-{Guid.NewGuid():N}.tmp"));
    }

    private static void CleanUp(string temporary)
    {
        // A takarítás nem fedheti el az írás vagy a véglegesítés eredeti hibáját.
        try { File.Delete(temporary); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
