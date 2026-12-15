using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Interfaces
{
    [Flags]
    public enum RewriteOutput
    {
        Automatic = 1, Alternative = 2, Both = Automatic | Alternative
    }

    /// <summary>Egyetlen SQL-utasításhoz önálló, egymástól független átírási javaslatokat készít.</summary>
    public interface ISqlRewriteRule
    {
        // Ismeretlen vagy külső szabály mindkét változatot előállíthatja.
        RewriteOutput Output => RewriteOutput.Both;
        IReadOnlyList<SqlRewriteSuggestion> Suggest(string sql);
    }
}
