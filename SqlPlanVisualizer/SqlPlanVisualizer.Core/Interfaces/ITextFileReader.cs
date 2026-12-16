namespace SqlPlanVisualizer.Core.Interfaces;

public interface ITextFileReader
{
    Task<string> ReadAsync(string path);
}
