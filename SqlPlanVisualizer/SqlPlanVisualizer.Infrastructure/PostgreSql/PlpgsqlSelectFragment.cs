using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Statikus SQL-utasítás a PL/pgSQL-törzsön belüli, ellenőrzött forráspozíciójával együtt.</summary>
public sealed class PlpgsqlSelectFragment
{
    private const int ReservedParameterStart = 1000000;
    private readonly Dictionary<int, Node> _bindings = [];
    /// <summary>A rutin változóhivatkozásait elkülönített szimbolikus paraméterekre cseréli, megőrizve az eredeti AST-csomópontokat.</summary>
    internal PlpgsqlSelectFragment(int number, int start, int length, string originalText, string sql, RoutineQueryContext context,
        string? intoClause, IReadOnlyList<string> variableNames, IReadOnlySet<string> qualifiers)
    {
        Number = number;
        Start = start;
        Length = length;
        OriginalText = originalText;
        Sql = sql;
        Context = context;
        IntoClause = intoClause;
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        var names = variableNames.ToHashSet(StringComparer.Ordinal);
        var bindingKeys = new Dictionary<string, int>(StringComparer.Ordinal);
        parsed.Rewrite(visit =>
        {
            if (visit.Node is ParamRef { Number: >= ReservedParameterStart })
                throw new InvalidOperationException("A rutin fenntartott paraméterszámot használ; ez a SELECT nem írható át automatikusan.");
            if (visit.Node is not ColumnRef column || column.Fields.Any(f => f.String is null)) return NodeEdit.Keep;
            string[] parts = column.Fields.Select(f => f.String.Sval).ToArray();
            bool variable = parts.Length > 0 && names.Contains(parts[0]) ||
                (parts.Length > 1 && qualifiers.Contains(parts[0]) && names.Contains(parts[1]));
            if (!variable) return NodeEdit.Keep;
            string key = string.Join("\0", parts);
            if (!bindingKeys.TryGetValue(key, out int id))
            {
                id = ReservedParameterStart + _bindings.Count;
                bindingKeys.Add(key, id);
                _bindings.Add(id, column.Clone().AsNode());
            }
            return NodeEdit.ReplaceWith(PgAst.Param(id));
        });
        RewriteSql = RoutineSqlPreparation.Deparse(parsed);
    }
    public int Number { get; internal set; }
    public int Start { get; }
    public int Length { get; }
    public string OriginalText { get; }
    public string Sql { get; }
    public string RewriteSql { get; }
    public RoutineQueryContext Context { get; }
    public string? IntoClause { get; }

    /// <summary>A szimbolikus és pozicionális paramétereket a rutin bemeneti paramétereinek indexéhez rendeli.</summary>
    private IReadOnlyDictionary<int, int> InputBindings(ParseResult parsed, IReadOnlyList<RoutineInputParameter> parameters, string routineName)
    {
        var result = new Dictionary<int, int>();
        foreach (var binding in _bindings)
        {
            var parts = binding.Value.ColumnRef.Fields.Select(f => f.String.Sval).ToArray();
            string? name = parts.Length == 1 ? parts[0] : parts.Length == 2 && parts[0] == routineName ? parts[1] : null;
            for (int i = 0; i < parameters.Count; i++)
            {
                if (parameters[i].Name != name || parameters[i].Mode != "IN") continue;
                result.Add(binding.Key, i);
                break;
            }
        }
        foreach (var entry in parsed.Walk())
        {
            if (entry.Node is ParamRef { Number: > 0 and < ReservedParameterStart } p && p.Number <= parameters.Count && parameters[p.Number - 1].Mode == "IN")
                result[p.Number] = p.Number - 1;
        }
        return result;
    }

    /// <summary>Deklarált típust ad a bekötött paraméterekhez, hogy az átíró szabály ne veszítse el a típusinformációt.</summary>
    internal (string Sql, IReadOnlyDictionary<int, int> Bindings) PrepareWithParameters(IReadOnlyList<RoutineInputParameter> parameters, string routineName)
    {
        var parsed = new PostgreSqlQueryParser().Parse(RewriteSql);
        var bindings = InputBindings(parsed, parameters, routineName);
        parsed.Rewrite(visit => visit.Node is ParamRef parameter && bindings.TryGetValue(parameter.Number, out int index) &&
            RoutineSelectPreparation.TryReadType(parameters[index].SqlType, out var type)
            ? NodeEdit.ReplaceWith(new TypeCast { Arg = parameter.Clone().AsNode(), TypeName = type }) : NodeEdit.Keep);
        return (RoutineSqlPreparation.Deparse(parsed), bindings);
    }

    internal IReadOnlyList<string> UnqualifiedInputs(IReadOnlyDictionary<int, int> bindings) => _bindings
        .Where(binding => bindings.ContainsKey(binding.Key) && binding.Value.ColumnRef.Fields.Count == 1)
        .Select(binding => binding.Value.ColumnRef.Fields[0].String.Sval).Distinct().ToArray();
    internal bool HasQualifiedInput(IReadOnlyDictionary<int, int> bindings) => _bindings
        .Any(binding => bindings.ContainsKey(binding.Key) && binding.Value.ColumnRef.Fields.Count > 1);

    /// <summary>Az átírt AST-ben visszateszi az eredeti változóneveket; a tesztértékek nem kerülnek a mentett rutinba.</summary>
    public string RestoreBindings(string rewrittenSql)
    {
        var parsed = new ExplainQueryValidator().ParseValidated(rewrittenSql);
        parsed.Rewrite(visit =>
        {
            if (visit.Node is not ParamRef { Number: >= ReservedParameterStart } parameter) return NodeEdit.Keep;
            if (!_bindings.TryGetValue(parameter.Number, out var original))
                throw new InvalidOperationException("Ismeretlen helyi változóhivatkozás az átírt SELECT-ben.");
            return NodeEdit.ReplaceWith(original.Clone());
        });
        return RoutineSqlPreparation.Deparse(parsed);
    }

    /// <summary>A SELECT-ből visszaállítja az eredeti PERFORM vagy SELECT INTO alakot, a célváltozók megtartásával.</summary>
    internal string ReplacementText(string restoredSql)
    {
        string sql = restoredSql.Trim().TrimEnd(';');
        if (Context == RoutineQueryContext.Perform)
        {
            var tokens = PlpgsqlNativeParser.Scan(sql);
            if (tokens.Count == 0 || !tokens[0].Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A PERFORM átírásának SELECT-tel kell kezdődnie.");
            sql = "PERFORM" + sql[tokens[0].End..];
        }
        if (IntoClause is { Length: > 0 })
        {
            int depth = 0;
            PlpgsqlNativeParser.Token? select = null;
            foreach (var token in PlpgsqlNativeParser.Scan(sql))
            {
                if (token.Text == "(") depth++;
                else if (token.Text == ")") depth--;
                if (depth == 0 && token.Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
                {
                    select = token;
                    break;
                }
            }
            if (select is null) throw new InvalidOperationException("Az INTO célváltozó helye nem állítható elő.");
            sql = sql.Insert(select.End, " " + IntoClause);
        }
        return sql;
    }
}

