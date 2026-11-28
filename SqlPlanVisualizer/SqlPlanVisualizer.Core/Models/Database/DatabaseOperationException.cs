namespace SqlPlanVisualizer.Core.Models.Database;

/// <summary>Adatbázis-kliens könyvtártól független, felületen megjeleníthető hiba.</summary>
public sealed class DatabaseOperationException(string message, string? sqlState, bool timedOut, Exception inner) : Exception(message, inner)
{
    public string? SqlState { get; } = sqlState;
    public bool TimedOut { get; } = timedOut;
}
