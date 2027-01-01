using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;

namespace SqlPlanVisualizer.Infrastructure.Diagnostics;

/// <summary>Technikai hibanapló. Kivételüzenetet, SQL-t, paramétereket és kapcsolatadatokat nem tárol.</summary>
public sealed class DiagnosticLog
{
    private readonly string _directory;
    private readonly object _gate = new();
    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SqlPlanVisualizer", "Diagnostics");
    public static DiagnosticLog Default { get; } = new(DefaultDirectory);
    public DiagnosticLog(string directory) => _directory = directory;

    /// <summary>Korlátozott méretű napi JSONL-naplóba ír technikai hibaláncot; SQL-t, jelszót és nyers hibaüzenetet nem ment.</summary>
    public void Write(string operation, Exception error, DiagnosticContext? context = null)
    {
        // A napló hibája nem írhatja felül az eredeti művelet eredményét.
        try
        {
            var errors = new List<object>();
            for (Exception? current = error; current is not null && errors.Count < 8; current = current.InnerException)
            {
                var frames = new StackTrace(current, false).GetFrames()?.Take(30).Select(f =>
                {
                    var method = f.GetMethod();
                    return method?.DeclaringType?.FullName + "." + method?.Name;
                }).ToArray();
                string? state = current is DbException db ? db.SqlState : null;
                if (state is not null && (state.Length != 5 || state.Any(c => !char.IsAsciiLetterOrDigit(c))))
                    state = null;
                errors.Add(new
                {
                    Type = current.GetType().FullName,
                    current.HResult,
                    SqlState = state,
                    Frames = frames
                });
            }
            string line = JsonSerializer.Serialize(new
            {
                Timestamp = DateTimeOffset.UtcNow,
                Operation = operation,
                ApplicationVersion = typeof(DiagnosticLog).Assembly.GetName().Version?.ToString(),
                Context = context,
                Errors = errors
            });
            lock (_gate)
            {
                Directory.CreateDirectory(_directory);
                string file = Path.Combine(_directory, $"diagnostic-{DateTime.UtcNow:yyyy-MM-dd}.jsonl");
                foreach (string old in Directory.EnumerateFiles(_directory, "diagnostic-????-??-??.jsonl"))
                {
                    if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(old)[11..], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var day) && day < DateTime.UtcNow.Date.AddDays(-14))
                        File.Delete(old);
                }
                // Legfeljebb napi 2 MB; ne növeljük korlátlanul a naplót ismétlődő hibákkal.
                long size = File.Exists(file) ? new FileInfo(file).Length : 0;
                if (size + System.Text.Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length <= 2 * 1024 * 1024)
                    File.AppendAllText(file, line + Environment.NewLine);
            }
        }
        catch (Exception) { /* A diagnosztika nem akadályozhatja az alkalmazást. */ }
    }
}
