namespace SqlPlanVisualizer.Core.Models.Database;

public sealed record DatabaseRoutine(uint Oid, string Schema, string Name, string Kind, string Arguments)
{
    public string Type => Kind == "p" ? "Tárolt eljárás" : "Függvény";
    public string Signature => $"{Schema}.{Name}({Arguments})";
}
