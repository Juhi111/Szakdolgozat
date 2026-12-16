using Google.Protobuf;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

/// <summary>Egy bejárt AST-csomópont helyét, típusát és szülői kapcsolatát tárolja.</summary>
public class AstVisitContext
{
    public AstVisitContext(int statementIndex, AstVisitContext? parent = null, string? fieldName = null, int? itemIndex = null, Type? nodeType = null,
        IMessage? node = null)
    {
        if (statementIndex < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(statementIndex), "StatementIndex must be greater than 0.");
        }

        StatementIndex = statementIndex;
        Parent = parent;
        FieldName = fieldName;
        ItemIndex = itemIndex;
        Node = node;
        NodeType = node?.GetType() ?? nodeType;
        Depth = parent is null ? 0 : parent.Depth + 1;
    }

    // Az utasítás sorszáma egytől, a listaindex nullától indul.
    public int StatementIndex { get; }

    public AstVisitContext? Parent { get; }

    public string? FieldName { get; }

    public int? ItemIndex { get; }

    public Type? NodeType { get; }

    public int Depth { get; }

    public IMessage? Node { get; }
}
