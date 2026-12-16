using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

/// <summary>A csomag kontextusából lekérdezési ágakat is megkülönböztető helymegjelölést készít.</summary>
public class AstPathFormatter
{
    public string Format(NodeVisit context)
    {
        var ancestors = context.Ancestors.Reverse().ToArray();
        if (ancestors.Length == 0) return context.Node.Descriptor.Name;
        var path = new List<string> { ancestors[0].Descriptor.Name };
        for (int i = 1; i < ancestors.Length; i++)
        {
            ancestors[i - 1].Walk(visit =>
            {
                if (!ReferenceEquals(visit.Node, ancestors[i])) return WalkAction.SkipChildren;
                path.Add(Segment(visit));
                return WalkAction.Stop;
            });
        }
        path.Add(Segment(context));
        return string.Join(" / ", path);
    }

    private static string Segment(NodeVisit visit) => (visit.FieldName ?? visit.Node.Descriptor.Name) +
        (visit.Index is int index ? $"[{index}]" : "");
}
