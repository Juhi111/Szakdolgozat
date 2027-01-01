namespace SqlPlanVisualizer.Core.Interfaces;

public interface ITextFileReader
{
    /// <summary>Szöveges forrásfájlt olvas be; a hívó dönti el, hogy SQL-ként vagy JSON-ként értelmezi.</summary>
    Task<string> ReadAsync(string path);
}
