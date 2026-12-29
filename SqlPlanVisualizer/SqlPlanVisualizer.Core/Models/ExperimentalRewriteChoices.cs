namespace SqlPlanVisualizer.Core.Models;

public static class ExperimentalRewriteChoices
{
    public static IReadOnlyList<string> Keys { get; } = Array.AsReadOnly(new[] { "distinct", "case", "prefix", "columns" });
    public static string Title(string key) => key switch
    {
        "distinct" => "DISTINCT elhagyása",
        "case" => "LOWER/UPPER elhagyása",
        "prefix" => "kezdő % elhagyása",
        "columns" => "SELECT * cseréje oszlopokra",
        _ => key
    };
}
